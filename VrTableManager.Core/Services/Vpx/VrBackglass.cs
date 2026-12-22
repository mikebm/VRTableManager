using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;

namespace VrTableManager.Services;

/// <summary>
/// Some VR tables made for VPX 10.8.0 (Darkest Dungeon) have a blank backglass panel in their cabinet and leave the
/// picture to their PuP pack. Under VPX 10.8.1 the PinUP Player plugin's backglass only appears on the backglass VPX
/// adds to the VR scene itself (AddBackglass), which VPX puts low over the playfield, sized from the table's width.
/// VPX 10.9 only converts such a panel to a backglass display itself when it isn't a 3D mesh (PinTable load), and
/// cabinet panels are, so those tables need this too. So do VR tables with art on their panel (Rocky Legends) whose
/// PuP pack has a video backglass of its own.
/// <para>
/// Adding a display to the table file instead doesn't work: VPX loads only as many items as GameData says, and
/// GameData is covered by the table's hash.
/// </para>
/// <para>
/// For such a table, a VR launch turns VPX's backglass on and moves it onto the cabinet's panel from the table's
/// script, through the script copy <see cref="VrRoomSwitch"/> plays beside the table: VPX creates it before the
/// script starts (as <c>vr_backglass</c>, or <c>vr_backglass001</c> when the name is taken), and the script can
/// reach it through <c>GetElements</c>. It has to stay in view: hidden, or moved inside the backbox, it stops
/// getting the picture, and a second display set to VPX's Backglass window shows nothing while it's there. The
/// table file isn't changed.
/// </para>
/// <para>
/// VPX's backglass keeps its own size (4:3, 1.2 × the table's width), so on a 16:9 panel its black edges stand a
/// little above and below the panel; the 16:9 picture inside fits the panel's width closely. On a screen much
/// smaller than it (Rocky Legends) they cover the cabinet, so a screen made for VPX 10.8's backglass is better
/// fixed in the table file instead, with a display of its own size (<see cref="FindScreen"/>); this is for a
/// table whose fix was declined, and for panels found only by their name.
/// </para>
/// <para>
/// A backglass can also be two flashers, BGDark and BGBright, that the script stands up with its SetBackglass
/// loop (Terminator 2), some hiding the panel behind them (Tales from the Crypt). VPX's backglass goes in
/// front of the flashers, drawn last so they don't paint over it.
/// </para>
/// <para>
/// <see cref="FindScreen"/> also offers a lone visible flasher showing "backglassimage", and a panel covering
/// the whole front of the backbox.
/// </para>
/// </summary>
public static partial class VrBackglass
{
    const int PrimitiveType = 19;
    const int FlasherType = 20;
    const int ExtRender = 4;
    const int BackglassWindow = 1; // VPXWINDOW_Backglass (VPX clamps External Renderer windows to Backglass..Topper)

    /// <summary>
    /// In front of the panel, toward the player: at 2 (about a millimetre) the headset's depth buffer let the panel
    /// hide it. Tables' own PuP DMD displays sit about 14 in front of their panel.
    /// </summary>
    const float InFront = 15f;

    const string BlockStart = "' VR Table Manager: VPX's VR backglass onto the cabinet (begin)";
    const string BlockEnd = "' VR Table Manager: VPX's VR backglass onto the cabinet (end)";
    const string CallMarker = "' VR Table Manager: VPX's VR backglass onto the cabinet (call)";

    /// <summary>Where VPX's backglass goes: its centre in table space and its tilt (rotation about X, degrees).</summary>
    /// <param name="Panel">The cabinet's backglass panel it goes over.</param>
    public sealed record Placement(string Panel, float X, float Y, float Height, float RotX)
    {
        /// <summary>PuP's backglass padding left and right ([Plugin.PUP] BGPadLeft/Right), fitting it to the panel.</summary>
        public int PadX { get; init; }

        /// <summary>PuP's backglass padding top and bottom ([Plugin.PUP] BGPadTop/Bottom).</summary>
        public int PadY { get; init; }

        /// <summary>Draw it after the table's other parts: flashers behind it would paint over it otherwise.</summary>
        public bool DrawLast { get; init; }
    }

    /// <summary>
    /// Where to put VPX's backglass for this table, or null when the table doesn't need it: no PuP pack showing a
    /// backglass, a display of its own already showing VPX's Backglass window, or no one upright backglass panel
    /// in its cabinet. Never throws.
    /// </summary>
    public static Placement? Find(string vpx) => ForLaunch(vpx, place: true).Placement;

    /// <summary>
    /// What a VR launch needs to know of the table's backglass, from one read of it: where to put VPX's backglass
    /// (<see cref="Find"/>; only with <paramref name="place"/>), and whether the table has a display of its own
    /// showing VPX's Backglass window (<see cref="HasOwnDisplay"/>). Never throws.
    /// </summary>
    public static (Placement? Placement, bool OwnDisplay) ForLaunch(string vpx, bool place)
    {
        try
        {
            using var root = RootStorage.OpenRead(vpx);
            var game = root.OpenStorage("GameStg");
            var parts = ScanParts(game);
            if (parts.OwnDisplay)
            {
                return (null, true);
            }
            return (
                place && ShowsBackglass(vpx)
                    ? Flashers(vpx, game, parts) ?? StandingFlasher(game, parts) ?? Read(vpx, game, parts)
                    : null,
                false
            );
        }
        catch (Exception)
        {
            return (null, false); // only advice for the launch: a table it can't read just plays as it is
        }
    }

    /// <summary>
    /// Whether the table's PuP pack draws a backglass: the pack's own files, or the script. A pack without
    /// screens.pup (Stranger Things' media-only one) gets its screens from the script, and a script can play on
    /// screen 2 whatever screens.pup says.
    /// </summary>
    static bool ShowsBackglass(string vpx, string? packsIn = null)
    {
        var dir = packsIn ?? Path.GetDirectoryName(vpx)!;
        return Directory.Exists(Path.Combine(dir, PupPacks.FolderName))
            && (
                ShowsPupBackglass(dir) == true
                || RomDetector.Inspect(vpx)
                    is { UsesPup: true, PupOff: false, PupOpensBackglass: true }
            );
    }

    /// <summary>
    /// The script with this app's block that moves VPX's backglass (none when <paramref name="placement"/> is
    /// null). A block from an earlier launch is taken out first, so a .vbs of the user's own doesn't collect them.
    /// The block does nothing on the desktop, where VPX adds no backglass.
    /// <para>
    /// The Sub goes at the end and its call at the top (after Option Explicit, which has to come first): a run-time
    /// error in the table's own top-level code stops the rest of it, which would skip a call at the end. VPX
    /// creates its backglass before the script starts, so it's there for the call. With
    /// <paramref name="reportPath"/>, the block writes what it found there (<see cref="TakeReport"/>).
    /// </para>
    /// </summary>
    public static string WithScript(string script, Placement? placement, string? reportPath = null)
    {
        var call = script.IndexOf(CallMarker, StringComparison.Ordinal);
        if (call >= 0)
        {
            var lineStart = script.LastIndexOf('\n', call) + 1;
            var lineEnd = script.IndexOf('\n', call);
            script = script[..lineStart] + (lineEnd < 0 ? "" : script[(lineEnd + 1)..]);
        }
        var start = script.IndexOf(BlockStart, StringComparison.Ordinal);
        var end = start < 0 ? -1 : script.IndexOf(BlockEnd, start, StringComparison.Ordinal);
        if (start >= 0 && end >= 0)
        {
            var after = end + BlockEnd.Length;
            if (script.AsSpan(after).StartsWith("\r\n"))
            {
                after += 2;
            }
            // The line break this app put before its block goes too.
            var before =
                start >= 2 && script.AsSpan(start - 2, 2).SequenceEqual("\r\n") ? start - 2 : start;
            script = script[..before] + script[after..];
        }
        if (placement == null)
        {
            return script;
        }

        static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        const string Sub = "VrtmPlaceVrBackglass";
        // One member at a time: set it and read it back, naming it in the report when VPX's object lacks it.
        static string MemberLines(string member, string value) =>
            $"\t\t\tErr.Clear : vrtmItem.{member} = {value}\r\n"
            + $"\t\t\tIf Err.Number <> 0 Then\r\n"
            + $"\t\t\t\tvrtmReport = vrtmReport & \" {member}: error \" & Err.Number : Err.Clear\r\n"
            + "\t\t\tElse\r\n"
            + $"\t\t\t\tvrtmReport = vrtmReport & \" {member} \" & vrtmItem.{member}\r\n"
            + "\t\t\tEnd If\r\n";
        var report =
            reportPath == null
                ? ""
                : "\tErr.Clear\r\n"
                    + "\tSet vrtmFile = CreateObject(\"Scripting.FileSystemObject\").CreateTextFile(\""
                    + reportPath.Replace("\"", "\"\"")
                    + "\", True)\r\n"
                    + "\tvrtmFile.Write vrtmReport\r\n"
                    + "\tvrtmFile.Close\r\n";
        var optionExplicit = OptionExplicitRegex().Match(script);
        var at = optionExplicit.Success ? optionExplicit.Index + optionExplicit.Length : 0;
        var head = script[..at];
        if (head.Length > 0 && !head.EndsWith('\n'))
        {
            head += "\r\n";
        }
        return head
            + $"{Sub} {CallMarker}\r\n"
            + script[at..]
            + "\r\n"
            + BlockStart
            + "\r\n"
            + $"Sub {Sub}\r\n"
            + "\tDim vrtmItem, vrtmName, vrtmReport, vrtmCount, vrtmFile, vrtmFound\r\n"
            + "\tvrtmReport = \"\" : vrtmCount = 0 : vrtmFound = False\r\n"
            + "\tOn Error Resume Next\r\n"
            + "\tFor Each vrtmItem In GetElements()\r\n"
            + "\t\tvrtmCount = vrtmCount + 1\r\n"
            // Only VPX's own: "vr_backglass", or "vr_backglass" and three digits (the table has none, see Read).
            + "\t\tvrtmName = LCase(vrtmItem.Name)\r\n"
            + "\t\tIf vrtmName = \"vr_backglass\" Or (Len(vrtmName) = 15 And Left(vrtmName, 12) = \"vr_backglass\" And IsNumeric(Mid(vrtmName, 13))) Then\r\n"
            + "\t\t\tErr.Clear : vrtmFound = True\r\n"
            + "\t\t\tvrtmReport = vrtmReport & vrtmItem.Name & \" (\" & TypeName(vrtmItem) & \")\"\r\n"
            + MemberLines("X", N(placement.X))
            + MemberLines("Y", N(placement.Y))
            + MemberLines("Height", N(placement.Height))
            + MemberLines("RotX", N(placement.RotX))
            + (placement.DrawLast ? MemberLines("DepthBias", N(VrDmdFix.FrontBias)) : "")
            + "\t\t\tvrtmReport = vrtmReport & \"; \"\r\n"
            + "\t\tEnd If\r\n"
            + "\tNext\r\n"
            + "\tIf Not vrtmFound Then\r\n"
            + "\t\tvrtmReport = \"not found among \" & vrtmCount & \" elements; \" & vrtmReport\r\n"
            + "\t\tIf Err.Number <> 0 Then vrtmReport = vrtmReport & \" (error \" & Err.Number & \": \" & Err.Description & \")\"\r\n"
            + "\tEnd If\r\n"
            + report
            + "\tOn Error Goto 0\r\n"
            + "End Sub\r\n"
            + BlockEnd
            + "\r\n";
    }

    /// <summary>Where a launch's block reports what it did (see <see cref="WithScript"/>).</summary>
    public static string ReportPath(string vpx) =>
        Path.Combine(
            Path.GetTempPath(),
            "vrtm-vr-backglass-" + Path.GetFileNameWithoutExtension(vpx) + ".txt"
        );

    /// <summary>
    /// Before a VR launch with the block: a report that says the block never ran, for it to overwrite. Never throws.
    /// </summary>
    public static void StartReport(string vpx)
    {
        try
        {
            File.WriteAllText(
                ReportPath(vpx),
                "the script never ran the block (VPX didn't play the script copy, or the script stopped before it)"
            );
        }
        catch (Exception) { } // the report is only a hint
    }

    /// <summary>The block's report from the last launch, removed once read; null when there's none. Never throws.</summary>
    public static string? TakeReport(string vpx)
    {
        try
        {
            var path = ReportPath(vpx);
            if (!File.Exists(path))
            {
                return null;
            }
            var text = File.ReadAllText(path).Trim().TrimEnd(';');
            File.Delete(path);
            return text.Length == 0 ? null : text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a PuP pack in the table's pupvideos\ draws on the Backglass screen (2), as its own files say: a
    /// screen placed onto it (<c>12,BackglassVideos,…,"2,14,15,72,63"</c>, even with screen 2 itself off), a
    /// trigger that plays on it, or screen 2 on with a picture or a looping video to start with. Screen 2 merely
    /// on, playing one video once (Rocky's "PuP on FullDMD" layout), is no backglass: the table's own art shows
    /// there. Null when there's no screens.pup at all: the script sets up the screens itself.
    /// </summary>
    public static bool? ShowsPupBackglass(string tableDir)
    {
        var pupDir = Path.Combine(tableDir, PupPacks.FolderName);
        if (!Directory.Exists(pupDir))
        {
            return false;
        }

        static bool Shown(string active) =>
            active.Trim().ToLowerInvariant() is not ("" or "off" or "musiconly");
        static IEnumerable<List<string>> Rows(string file) =>
            File.Exists(file)
                ? File.ReadLines(file).Skip(1).Take(2000).Select(PupPackOptions.CsvFields)
                : [];

        var anyScreens = false;
        foreach (var pack in PupPacks.PackRoots(pupDir))
        {
            var screens = Path.Combine(pack, "screens.pup");
            if (!File.Exists(screens))
            {
                continue;
            }

            anyScreens = true;
            // ScreenNum,ScreenDes,PlayList,PlayFile,Loopit,Active,Priority,CustomPos
            var two = false;
            foreach (var cols in Rows(screens).Where(c => c.Count >= 6 && Shown(c[5])))
            {
                if (cols.Count >= 8 && cols[7].Split(',')[0].Trim() == "2" && cols[0].Trim() != "2")
                {
                    return true;
                }
                if (cols[0].Trim() == "2")
                {
                    two = true;
                    var file = cols[3].Trim();
                    var picture =
                        Path.GetExtension(file).ToLowerInvariant()
                        is ".png"
                            or ".jpg"
                            or ".jpeg"
                            or ".bmp"
                            or ".gif";
                    if (file.Length > 0 && (picture || cols[4].Trim() == "1"))
                    {
                        return true;
                    }
                }
            }
            // ID,Active,Descript,Trigger,ScreenNum,…
            if (
                two
                && Rows(Path.Combine(pack, "triggers.pup"))
                    .Any(c => c.Count >= 5 && c[4].Trim() == "2" && c[1].Trim() == "1")
            )
            {
                return true;
            }
        }
        return anyScreens ? false : null;
    }

    /// <summary>
    /// Whether a PuP pack in the table's pupvideos\ has a trigger that plays video on the Backglass screen (2):
    /// a video file, or a playlist folder with videos in it.
    /// </summary>
    static bool PlaysBackglassVideo(string tableDir)
    {
        static bool Video(string file) =>
            Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".m4v" or ".avi" or ".mov" or ".wmv";

        // ID,Active,Descript,Trigger,ScreenNum,PlayList,PlayFile,…
        return PupPacks
            .PackRoots(Path.Combine(tableDir, PupPacks.FolderName))
            .Any(pack =>
            {
                var triggers = Path.Combine(pack, "triggers.pup");
                return File.Exists(triggers)
                    && File.ReadLines(triggers)
                        .Skip(1)
                        .Take(2000)
                        .Select(PupPackOptions.CsvFields)
                        .Where(c => c.Count >= 7 && c[1].Trim() == "1" && c[4].Trim() == "2")
                        .Any(c =>
                        {
                            var file = c[6].Trim();
                            if (file.Length > 0)
                            {
                                return Video(file);
                            }
                            var list = Path.Combine(pack, c[5].Trim());
                            return Directory.Exists(list) && Directory.EnumerateFiles(list).Any(Video);
                        });
            });
    }

    /// <summary>A primitive or flasher of the table, by its GameItem stream number.</summary>
    sealed record Part(int Item, string Name, Dictionary<string, byte[]> Fields);

    /// <summary>What <see cref="ScanParts"/> found among the table's parts.</summary>
    sealed class Parts
    {
        /// <summary>A display of the table's own showing VPX's Backglass window.</summary>
        public bool OwnDisplay;

        /// <summary>An item of the table's own named like the one VPX adds.</summary>
        public bool AddedName;
        public readonly List<Part> Panels = [];
        public readonly List<Part> Screens = [];

        /// <summary>Flashers showing the "backglassimage" picture, which VPX 10.9 doesn't convert.</summary>
        public readonly List<Part> FlatScreens = [];

        /// <summary>A flasher that's the unlit backglass picture (BGDark).</summary>
        public readonly List<Part> DarkArt = [];
        public readonly List<Part> StandingArt = [];

        /// <summary>Each DMD flasher's height, depth bias and visibility, for a panel covering the whole front.</summary>
        public readonly List<(float Height, float Bias, bool Shown)> Dmds = [];

        /// <summary>A flasher to copy the screen's display from (<see cref="ScreenFlasher"/>).</summary>
        public int? Template;
    }

    static Parts ScanParts(Storage game)
    {
        var found = new Parts();
        int? anyFlasher = null;
        for (var i = 0; game.TryOpenStream("GameItem" + i, out var s) && s != null; i++)
        {
            var d = ReadAll(s);
            var type = d.Length >= 4 ? BitConverter.ToInt32(d, 0) : -1;
            if (type != PrimitiveType && type != FlasherType)
            {
                continue;
            }

            var fields = TopFields(d);
            var name = Name(fields);
            if (type == FlasherType)
            {
                anyFlasher ??= i;
                if (
                    name.Contains("dmd", StringComparison.OrdinalIgnoreCase)
                    && fields.TryGetValue("FHEI", out var height)
                )
                {
                    found.Dmds.Add(
                        (
                            BitConverter.ToSingle(height, 0),
                            fields.TryGetValue("FLDB", out var bias)
                                ? BitConverter.ToSingle(bias, 0)
                                : 0,
                            !(fields.TryGetValue("FVIS", out var shown) && Int(shown) == 0)
                        )
                    );
                }
                if (DarkArtName().IsMatch(name))
                {
                    found.DarkArt.Add(new(i, name, fields));
                }
                if (StandingArtName().IsMatch(name))
                {
                    found.StandingArt.Add(new(i, name, fields));
                }
                if (IsFlatScreen(fields))
                {
                    found.FlatScreens.Add(new(i, name, fields));
                }
                if (fields.ContainsKey("RDMD"))
                {
                    found.Template ??= i; // saved by a VPX that writes the render mode: closest to what's needed
                }
                if (
                    fields.TryGetValue("RDMD", out var rdmd)
                    && Int(rdmd) == ExtRender
                    && fields.TryGetValue("RSTL", out var rstl)
                    && Int(rstl) <= BackglassWindow
                )
                {
                    found.OwnDisplay = true;
                }
            }
            if (AddedName().IsMatch(name))
            {
                found.AddedName = true;
            }
            if (type == PrimitiveType && PanelName().IsMatch(name))
            {
                found.Panels.Add(new(i, name, fields));
            }
            if (
                type == PrimitiveType
                && Text(fields, "IMAG").Equals(CaptureImage, StringComparison.OrdinalIgnoreCase)
                // A topper showing the same picture (Austin Powers) isn't the backglass screen.
                && !name.Contains("topper", StringComparison.OrdinalIgnoreCase)
            )
            {
                found.Screens.Add(new(i, name, fields));
            }
        }
        found.Template ??= anyFlasher;
        return found;
    }

    static Placement? Read(string vpx, Storage game, Parts parts)
    {
        // A display of the table's own already shows VPX's Backglass window; an item named like the one VPX adds
        // couldn't be told apart from it by the script.
        if (parts.OwnDisplay || parts.AddedName)
        {
            return null;
        }
        // The screen the table made for VPX 10.8's backglass wins over a panel found by its name (Rocky Legends:
        // its PinCab_DMDglass screen sits in front of the art on Primary_backglass01).
        var candidates = parts.Screens.Count > 0 ? parts.Screens : parts.Panels;
        if (candidates.Count != 1)
        {
            return null;
        }

        // The panel may have art of its own: the pack shows a backglass, which goes in front of it.
        var panel = candidates[0];
        if (PanelCorners(panel.Fields, out _) is not { } c)
        {
            return null;
        }
        // A panel that isn't quite square has art a still picture adds nothing to (Die Hard Trilogy): it gets the
        // backglass only for a pack that plays video on it.
        if (
            parts.Screens.Count == 0
            && PanelCorners(panel.Fields, out _, square: true) == null
            && !PlaysBackglassVideo(Path.GetDirectoryName(vpx)!)
        )
        {
            return null;
        }

        var (x, y, z, rotX, panelW, panelH) = Frame(BackglassArea(c, parts.Dmds), InFront);
        return Padded(game, new Placement(panel.Name, x, y, z, rotX), panelW, panelH);
    }

    /// <summary>
    /// VPX's backglass can't be resized from the script (4:3, 1.2 × the table's width), so the PuP picture is
    /// padded in to the panel's size instead ([Plugin.PUP] BGPad*, in table units). Bigger than the panel all
    /// round (Rocky Legends' screen) its black edges stand out around it: such a screen gets its own display
    /// instead (<see cref="FindScreen"/>).
    /// </summary>
    static Placement Padded(Storage game, Placement placement, float panelW, float panelH)
    {
        if (TableWidth(game) is not { } width)
        {
            return placement;
        }
        var w = AddedScale * width;
        var h = w * 3 / 4;
        return placement with
        {
            PadX = (int)Math.Clamp(MathF.Floor((w - panelW) / 2), 0, 4096),
            PadY = (int)Math.Clamp(MathF.Floor((h - panelH) / 2), 0, 4096),
        };
    }

    /// <summary>
    /// Whether a cabinet panel covers the screen: how far its face stands in front of the screen's (0 when it's
    /// behind), or null when none does. Null too for a screen with a DMD on it, which has to stay in front (Rocky
    /// Legends).
    /// </summary>
    static float? Covered(Part screen, Vector3[] c, float front, Parts parts)
    {
        var (x, y, z, _, width, height) = Frame(c, front);
        var (top, bottom) = ((c[0].Z + c[1].Z) / 2, (c[2].Z + c[3].Z) / 2);
        if (parts.Dmds.Any(d => d.Shown && d.Height > bottom && d.Height < top))
        {
            return null;
        }
        float? covered = null;
        foreach (var p in parts.Panels)
        {
            if (p.Item == screen.Item || PanelCorners(p.Fields, out var face) is not { } other)
            {
                continue;
            }
            var (px, py, pz, rotX, pw, ph) = Frame(other, face);
            if (
                MathF.Abs(px - x) > width / 4
                || MathF.Abs(pz - z) > height / 4
                || pw < 0.75f * width
                || ph < 0.75f * height
            )
            {
                continue;
            }
            // The panel's face at the screen's centre height, measured from the screen's along its normal.
            var lean = (90 + rotX) * MathF.PI / 180;
            var ahead = (py - (z - pz) * MathF.Tan(lean) - y) * MathF.Cos(lean);
            // Further than 100 isn't this backbox's panel.
            if (MathF.Abs(ahead) < 100)
            {
                covered = MathF.Max(covered ?? 0, ahead);
            }
        }
        return covered;
    }

    /// <summary>
    /// Where VPX's backglass goes on a cabinet whose backglass is a flasher saved standing up, with the script
    /// swapping its picture (VRBackglassFlasher in Game of Thrones): just in front of it, drawn last. Null unless
    /// there's one such flasher and no panel or screen that shows.
    /// </summary>
    static Placement? StandingFlasher(Storage game, Parts parts)
    {
        if (
            parts
                is not {
                    OwnDisplay: false,
                    AddedName: false,
                    Screens: [],
                    DarkArt: [],
                    StandingArt: [var art]
                }
            || parts.Panels.Any(p => !p.Fields.TryGetValue("TVIS", out var seen) || Int(seen) != 0)
            || DragBounds(game, art.Item) is not var (x, y, width, height)
            || !art.Fields.TryGetValue("FHEI", out var z)
            || !art.Fields.TryGetValue("FROX", out var r)
        )
        {
            return null;
        }
        var rotX = BitConverter.ToSingle(r, 0);
        rotX = rotX > 180 ? rotX - 360 : rotX; // 272.8 is saved for -87.2
        if (MathF.Abs(rotX + 90) > 15)
        {
            return null; // lying flat or leaning: not a backglass
        }
        var lean = (rotX + 90) * MathF.PI / 180;
        var placement = new Placement(
            art.Name,
            x,
            y + InFront * MathF.Cos(lean),
            BitConverter.ToSingle(z, 0) + InFront * MathF.Sin(lean),
            rotX
        )
        {
            DrawLast = true,
        };
        return Padded(game, placement, width, height);
    }

    /// <summary>
    /// Where VPX's backglass goes for a backglass made of flashers: in front of BGDark, where the script's
    /// SetBackglass loop puts it (<c>obj.height = - obj.y + 255</c>, <c>obj.y = -75</c>, <c>obj.rotx = -91.8</c>).
    /// Null without one BGDark flasher that the loop moves, or with a panel the script doesn't hide for it.
    /// </summary>
    static Placement? Flashers(string vpx, Storage game, Parts parts)
    {
        if (
            parts
                is not {
                    OwnDisplay: false,
                    AddedName: false,
                    Screens: [],
                    Panels: var panels,
                    DarkArt: [var art]
                }
            || DragBounds(game, art.Item) is not var (x, oldY, artW, artH)
        )
        {
            return null;
        }
        var code = ScriptText.WithoutComments(RomAudio.Script(vpx));
        // A table with a panel too uses the flashers only when the script swaps them for it (Tales from the Crypt).
        bool Sets(string item, string value) =>
            Regex.IsMatch(
                code,
                $@"\b{Regex.Escape(item)}\s*\.\s*visible\s*=\s*(?:{value})\b",
                RegexOptions.IgnoreCase
            );
        if (panels.Count > 0 && !(Sets(art.Name, "1|True") && panels.All(p => Sets(p.Name, "0|False"))))
        {
            return null;
        }
        foreach (var collection in Collections(game, art.Name))
        {
            var loop = Regex.Match(
                code,
                $@"For\s+Each\s+(?<v>\w+)\s+In\s+{Regex.Escape(collection)}\b(?<body>[\s\S]*?)\bNext\b",
                RegexOptions.IgnoreCase
            );
            // A collection the script shows and hides too has other loops; the one that moves it is wanted.
            for (; loop.Success; loop = loop.NextMatch())
            {
                var body = loop.Groups["body"].Value;
                var v = Regex.Escape(loop.Groups["v"].Value);
                float? Set(string member, string before = "") =>
                    Regex.Match(
                        body,
                        $@"\b{v}\.{member}\s*=\s*{before}(?<n>-?\d+(?:\.\d+)?)",
                        RegexOptions.IgnoreCase
                    )
                        is { Success: true } m
                        ? float.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)
                        : null;
                if (Set("height", $@"-\s*{v}\.y\s*\+\s*") is not { } up || Set("y") is not { } y)
                {
                    continue;
                }
                var rotX =
                    Set("rotx")
                    ?? (
                        art.Fields.TryGetValue("FROX", out var r)
                            ? BitConverter.ToSingle(r, 0)
                            : -90f
                    );
                var lean = (rotX + 90) * MathF.PI / 180;
                // "obj.x = obj.x - 30" moves it sideways; a plain "obj.x = obj.x" doesn't.
                var aside = Regex.Match(
                    body,
                    $@"\b{v}\.x\s*=\s*{v}\.x\s*(?<sign>[-+])\s*(?<n>\d+(?:\.\d+)?)",
                    RegexOptions.IgnoreCase
                );
                var shift = aside.Success
                    ? float.Parse(
                        aside.Groups["sign"].Value + aside.Groups["n"].Value,
                        CultureInfo.InvariantCulture
                    )
                    : 0;
                var placement = new Placement(
                    art.Name,
                    x + shift,
                    y + InFront * MathF.Cos(lean),
                    up - oldY + InFront * MathF.Sin(lean),
                    rotX
                )
                {
                    DrawLast = true,
                };
                return Padded(game, placement, artW, artH);
            }
        }
        return null;
    }

    /// <summary>
    /// A flasher's centre and size, from its drag points (VPX ignores the saved FLAX and FLAY). Null when it has
    /// none.
    /// </summary>
    static (float X, float Y, float Width, float Height)? DragBounds(Storage game, int item)
    {
        if (!game.TryOpenStream("GameItem" + item, out var s) || s == null)
        {
            return null;
        }
        var d = ReadAll(s);
        List<float> xs = [],
            ys = [];
        for (var p = 4; p + 8 <= d.Length; )
        {
            var len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                break;
            }
            if (Encoding.ASCII.GetString(d, p + 4, 4) == "VCEN" && len >= 12)
            {
                xs.Add(BitConverter.ToSingle(d, p + 8));
                ys.Add(BitConverter.ToSingle(d, p + 12));
            }
            p += 4 + len;
        }
        return xs.Count < 3
            ? null
            : (
                (xs.Max() + xs.Min()) / 2,
                (ys.Max() + ys.Min()) / 2,
                xs.Max() - xs.Min(),
                ys.Max() - ys.Min()
            );
    }

    static bool IsWholeFront(Part panel, Parts parts) =>
        PanelCorners(panel.Fields, out _) is { } c && BackglassArea(c, parts.Dmds) != c;

    /// <summary>
    /// The part of a panel the backglass goes on. Some cabinets (Austin Powers, Indiana Jones) have one squarish
    /// panel for the whole front of the backbox, with the speakers and DMD on the bottom of it. Such a panel, with
    /// a DMD in its bottom third, gets the top part only. Any other panel is all backglass.
    /// </summary>
    static Vector3[] BackglassArea(Vector3[] c, List<(float Height, float Bias, bool Shown)> dmds)
    {
        const float Squarish = 1.2f; // width over height; panels with only the backglass seen are 1.35 or wider
        const float BackglassShape = 1.36f; // width over height of the art on Austin Powers' panel
        var (_, _, _, _, width, height) = Frame(c, 0);
        var top = (c[0].Z + c[1].Z) / 2;
        var bottom = (c[2].Z + c[3].Z) / 2;
        var third = bottom + (top - bottom) / 3;
        if (
            width >= Squarish * height
            || !dmds.Any(d => d.Shown && d.Height > bottom && d.Height < third)
        )
        {
            return c;
        }
        var part = width / BackglassShape / height;
        return [c[0], c[1], Vector3.Lerp(c[0], c[2], part), Vector3.Lerp(c[1], c[3], part)];
    }

    /// <summary>
    /// The centre of a panel (corners as <see cref="PanelCorners"/> gives them) moved <paramref name="offset"/>
    /// toward the player along its normal, the X rotation that tilts an upright flasher (-90) back like the panel,
    /// and the panel's width and (slanted) height.
    /// </summary>
    static (float X, float Y, float Z, float RotX, float Width, float Height) Frame(
        Vector3[] c,
        float offset
    )
    {
        var topY = (c[0].Y + c[1].Y) / 2;
        var botY = (c[2].Y + c[3].Y) / 2;
        var topZ = (c[0].Z + c[1].Z) / 2;
        var botZ = (c[2].Z + c[3].Z) / 2;
        var lean = MathF.Atan2(botY - topY, topZ - botZ);
        return (
            (c[0].X + c[1].X) / 2,
            (topY + botY) / 2 + offset * MathF.Cos(lean),
            (topZ + botZ) / 2 + offset * MathF.Sin(lean),
            -(90f - lean * 180f / MathF.PI),
            c[1].X - c[0].X,
            MathF.Sqrt((botY - topY) * (botY - topY) + (topZ - botZ) * (topZ - botZ))
        );
    }

    /// <summary>The cabinet screen <see cref="FindScreen"/> turns into a backglass display.</summary>
    /// <param name="WholeFront">
    /// A panel covering the whole front of the backbox (<see cref="BackglassArea"/>), not a screen made for VPX.
    /// </param>
    /// <param name="Art">A backglass flasher bigger than the backglass VPX adds (Tales from the Crypt).</param>
    /// <param name="Oversized">A backglass panel bigger than the backglass VPX adds (Star Trek).</param>
    public sealed record Screen(
        int Item,
        string Name,
        bool WholeFront = false,
        bool Art = false,
        bool Oversized = false
    );

    /// <summary>
    /// A VR table's cabinet screen made for VPX 10.8's backglass (a part showing the "backglassimage" picture, which
    /// VPX 10.8 swapped for the backglass) that no longer works in VPX 10.9: it converts such a part to a backglass display
    /// itself only when it isn't a 3D mesh, and cabinet screens are (Rocky Legends, Stranger Things). Null when the
    /// table has none, has more than one, already has a display showing VPX's Backglass window, or has nothing to
    /// show there (no .directb2s beside the table and no PuP pack drawing a backglass), or when the script uses the screen in a way a flasher doesn't
    /// support (<see cref="ScriptKeepsWorking"/>). Never throws.
    /// <para>
    /// The fix (<see cref="ScreenFlasher"/>, applied with <see cref="VrDmdFix"/>) is what VPX 10.9 does for parts that
    /// aren't meshes: a display of the screen's size in its place, showing VPX's Backglass window. Unlike VPX's own
    /// backglass (<see cref="Find"/>), it fits the screen.
    /// </para>
    /// <para>
    /// Also a panel covering the whole front of the backbox, when a PuP pack draws a backglass (Austin Powers,
    /// which showed its videos over all of it, with the DMD in front).
    /// </para>
    /// </summary>
    public static Screen? FindScreen(
        string vpx,
        bool backglassFile = true,
        bool pupPlugin = true,
        string? packsIn = null
    )
    {
        try
        {
            var pupBackglass = pupPlugin && ShowsBackglass(vpx, packsIn);
            // VPX's B2S plugin draws the .directb2s into the same Backglass window as a PuP pack's backglass.
            if (!(backglassFile && File.Exists(Backglasses.PathFor(vpx))) && !pupBackglass)
            {
                return null;
            }

            using var root = RootStorage.OpenRead(vpx);
            var game = root.OpenStorage("GameStg");
            var parts = ScanParts(game);
            // The same for a flasher saved standing up, a little bigger than VPX's backglass (Game of Thrones).
            if (
                pupBackglass
                && parts.StandingArt is [var standing]
                && TableWidth(game) is { } tableWidth
                && DragBounds(game, standing.Item) is { } size
                && size.Width >= 1.03f * AddedScale * tableWidth
                && StandingFlasher(game, parts) != null
            )
            {
                return new Screen(standing.Item, standing.Name, Art: true);
            }
            // A backglass made of flashers that VPX's backglass would leave a border on: the picture itself shows
            // the video instead. It stays a flasher, moved and shown by the script as before.
            if (
                pupBackglass
                && parts.DarkArt is [var art]
                && TableWidth(game) is { } width
                && DragBounds(game, art.Item) is { } bounds
                && bounds.Width >= 1.05f * AddedScale * width
                && Flashers(vpx, game, parts) != null
            )
            {
                return new Screen(art.Item, art.Name, Art: true);
            }
            // A flasher stays a flasher, so the script keeps working. Only worth it for a PuP pack's videos.
            if (
                parts is { OwnDisplay: false, Screens: [], FlatScreens: [var flat] }
                // A hidden one is an overlay the script shows now and then (BGDark), not the screen.
                && !(flat.Fields.TryGetValue("FVIS", out var seen) && Int(seen) == 0)
                && pupBackglass
            )
            {
                return new Screen(flat.Item, flat.Name);
            }
            // A lone panel: one covering the whole front, or a square one VPX's backglass would leave a border on.
            Part? front = null;
            var oversized = false;
            if (
                parts is { Screens: [], FlatScreens: [], Panels: [var panel] }
                && pupBackglass
                && PanelCorners(panel.Fields, out _) is { } c
            )
            {
                var whole = BackglassArea(c, parts.Dmds) != c;
                oversized =
                    !whole
                    && PanelCorners(panel.Fields, out _, square: true) != null
                    && TableWidth(game) is { } across
                    && c[1].X - c[0].X >= 1.05f * AddedScale * across;
                front = whole || oversized ? panel : null;
            }
            var screen = front ?? (parts.Screens is [var only] ? only : null);
            return
                parts is { OwnDisplay: false, Template: not null }
                && screen != null
                && screen.Fields.TryGetValue("U3DM", out var mesh)
                && Int(mesh) != 0
                && PanelCorners(screen.Fields, out _) != null
                && ScriptKeepsWorking(
                    RomAudio.Script(vpx),
                    screen.Name,
                    Collections(game, screen.Name)
                )
                ? new Screen(screen.Item, screen.Name, IsWholeFront(screen, parts), Oversized: oversized)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the table has a display of its own showing VPX's Backglass window (a screen fixed with
    /// <see cref="FindScreen"/>, or one made that way): VPX's own backglass would only get in its way. Never throws.
    /// </summary>
    public static bool HasOwnDisplay(string vpx)
    {
        try
        {
            using var root = RootStorage.OpenRead(vpx);
            return ScanParts(root.OpenStorage("GameStg")).OwnDisplay;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the GameItem <paramref name="now"/> is what <see cref="ScreenFlasher"/> makes of the screen
    /// <paramref name="was"/>: a display of VPX's Backglass window under the screen's name.
    /// </summary>
    internal static bool IsScreenFix(byte[] was, byte[] now)
    {
        if (was.Length < 4 || now.Length < 4)
        {
            return false;
        }
        var screen = TopFields(was);
        var display = TopFields(now);
        if (BitConverter.ToInt32(was, 0) == FlasherType)
        {
            return IsFlatScreen(screen) && now.AsSpan().SequenceEqual(VrDmdFix.ShowBackglass(was))
                || (DarkArtName().IsMatch(Name(screen)) || StandingArtName().IsMatch(Name(screen)))
                    && now.AsSpan().SequenceEqual(ArtDisplay(was));
        }
        return BitConverter.ToInt32(was, 0) == PrimitiveType
            && BitConverter.ToInt32(now, 0) == FlasherType
            && (
                Text(screen, "IMAG").Equals(CaptureImage, StringComparison.OrdinalIgnoreCase)
                || PanelName().IsMatch(Name(screen)) // a whole front
            )
            && Name(screen).Equals(Name(display), StringComparison.Ordinal)
            && display.TryGetValue("RDMD", out var rdmd)
            && Int(rdmd) == ExtRender
            && display.TryGetValue("RSTL", out var rstl)
            && Int(rstl) == BackglassWindow;
    }

    /// <summary>
    /// A backglass flasher made a display of VPX's Backglass window. Its colour, opacity and picture are cleared so
    /// they don't tint the video, and it's drawn last so the lamp flashers behind don't paint over it.
    /// </summary>
    static byte[] ArtDisplay(byte[] flasher)
    {
        var d = VrDmdFix.ShowBackglass(flasher);
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        var copied = 0;
        for (var p = 4; p + 8 <= d.Length; )
        {
            var len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                break;
            }
            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            if (tag is "DPNT" or "ENDB")
            {
                break;
            }
            byte[]? value = tag switch
            {
                "COLR" => BitConverter.GetBytes(0xFFFFFF),
                "FALP" => BitConverter.GetBytes(100),
                "FLDB" => BitConverter.GetBytes(VrDmdFix.FrontBias),
                // An empty string, or off.
                "ADDB" or "IMAG" or "IMAB" or "LMAP" => BitConverter.GetBytes(0),
                _ => null,
            };
            if (value != null)
            {
                w.Write(d, copied, p - copied);
                w.Write(4 + value.Length);
                w.Write(Encoding.ASCII.GetBytes(tag));
                w.Write(value);
                copied = p + 4 + len;
            }
            p += 4 + len;
        }
        w.Write(d, copied, d.Length - copied);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>A flasher showing the "backglassimage" picture rather than VPX's Backglass window.</summary>
    static bool IsFlatScreen(Dictionary<string, byte[]> flasher) =>
        Text(flasher, "IMAG").Equals(CaptureImage, StringComparison.OrdinalIgnoreCase)
        && !(flasher.TryGetValue("RDMD", out var rdmd) && Int(rdmd) == ExtRender);

    /// <summary>
    /// The GameItem stream that replaces the screen <paramref name="item"/>: a flasher of the screen's size in its
    /// place (just in front of it for a whole front), rendered by the External Renderer showing VPX's Backglass
    /// window, with the screen's name, visibility and editor layer. It's drawn first (depth bias 10000, as VPX's own
    /// backglass), or just before the DMD on a whole front. A flasher showing "backglassimage" is only given the
    /// render mode. Otherwise it's a copy of one of the table's flashers (<see cref="Parts.Template"/>),
    /// so every setting VPX reads is there, in the form this table's VPX wrote it. Null when the screen or a
    /// flasher to copy isn't there.
    /// </summary>
    internal static byte[]? ScreenFlasher(Storage game, int item)
    {
        var parts = ScanParts(game);
        if (parts.FlatScreens.Any(p => p.Item == item))
        {
            if (!game.TryOpenStream("GameItem" + item, out var fs) || fs == null)
            {
                return null;
            }
            using (fs)
            {
                return VrDmdFix.ShowBackglass(ReadAll(fs));
            }
        }
        if (parts.DarkArt.Concat(parts.StandingArt).Any(p => p.Item == item))
        {
            if (!game.TryOpenStream("GameItem" + item, out var art) || art == null)
            {
                return null;
            }
            using (art)
            {
                return ArtDisplay(ReadAll(art));
            }
        }
        var screen = parts.Screens.Concat(parts.Panels).FirstOrDefault(p => p.Item == item);
        if (
            screen == null
            || parts.Template is not { } template
            || PanelCorners(screen.Fields, out var front) is not { } c
            || !game.TryOpenStream("GameItem" + template, out var ts)
            || ts == null
        )
        {
            return null;
        }

        var t = ReadAll(ts);
        // On the screen's face, where VPX 10.9 puts its own conversions: parts the table puts just in front of the
        // screen (Rocky Legends' DMD, under 2 in front) have to stay in front, and in a headset a display even 1 closer
        // covers them.
        // A whole front goes further out: cabinet parts about 2 from such a panel showed through the picture (Austin
        // Powers' trim bar in front, Indiana Jones' backbox just behind). Its DMD is a flasher, drawn after the
        // display, so stays in front.
        var whole = BackglassArea(c, parts.Dmds) != c;
        // A screen with a painted panel over it goes in front of that panel.
        var over = whole ? null : Covered(screen, c, front, parts);
        var (x, y, z, rotX, w, h) = Frame(
            c,
            over is { } ahead ? front + ahead + InFront
                : whole ? front + InFront
                : front
        );

        // The template's own records, then its first drag point (DPNT and its records, to their ENDB), then its end.
        var top = new List<(string Tag, int Offset, int Size)>();
        var p = 4;
        while (p + 8 <= t.Length)
        {
            var len = BitConverter.ToInt32(t, p);
            if (len < 4 || len > t.Length - p - 4)
            {
                return null;
            }
            var tag = Encoding.ASCII.GetString(t, p + 4, 4);
            if (tag is "DPNT" or "ENDB")
            {
                break;
            }
            top.Add((tag, p, 4 + len));
            p += 4 + len;
        }
        if (p + 8 > t.Length || Encoding.ASCII.GetString(t, p + 4, 4) != "DPNT")
        {
            return null;
        }
        var pointStart = p;
        int? vcen = null;
        var pointLen = BitConverter.ToInt32(t, p);
        if (pointLen < 4 || pointLen > t.Length - p - 4)
        {
            return null;
        }
        p += 4 + pointLen;
        while (true)
        {
            if (p + 8 > t.Length)
            {
                return null;
            }
            var len = BitConverter.ToInt32(t, p);
            if (len < 4 || len > t.Length - p - 4)
            {
                return null;
            }
            var tag = Encoding.ASCII.GetString(t, p + 4, 4);
            if (tag == "VCEN" && len >= 12)
            {
                vcen ??= p + 8;
            }
            p += 4 + len;
            if (tag == "ENDB")
            {
                break;
            }
        }
        if (vcen is not { } vcenAt)
        {
            return null;
        }
        var point = t[pointStart..p];
        vcenAt -= pointStart;

        using var ms = new MemoryStream();
        var bw = new BinaryWriter(ms);
        void Raw(string tag, ReadOnlySpan<byte> data)
        {
            bw.Write(4 + data.Length);
            bw.Write(Encoding.ASCII.GetBytes(tag));
            bw.Write(data);
        }
        void Float(string tag, float v) => Raw(tag, BitConverter.GetBytes(v));
        void Integer(string tag, int v) => Raw(tag, BitConverter.GetBytes(v));

        var renderModeWritten = false;
        void RenderMode()
        {
            if (!renderModeWritten)
            {
                Integer("RDMD", ExtRender);
                Integer("RSTL", BackglassWindow);
                renderModeWritten = true;
            }
        }
        var visible = !screen.Fields.TryGetValue("TVIS", out var tvis) || Int(tvis) != 0;
        // Drawn before the table's other parts, as VPX draws its own backglass: in VR an External Renderer display
        // writes no depth, so drawn after the DMD in front of it (Rocky Legends' DMD002) it would cover it. The
        // screen it replaces was drawn with the solid parts, before them.
        var depthBias = 10000f;
        // Under a painted panel, drawn last: the panel painted over it (Teenage Mutant Ninja Turtles).
        if (over != null)
        {
            depthBias = VrDmdFix.FrontBias;
        }
        // On a whole front, drawn after the cabinet's see-through parts and just before the DMD: drawn first, a
        // backbox of such a material (Indiana Jones) painted over the picture. VPX draws the highest
        // (bias - height) first.
        if (whole)
        {
            var (top2, bottom) = ((c[0].Z + c[1].Z) / 2, (c[2].Z + c[3].Z) / 2);
            depthBias =
                z
                + 1
                + parts
                    .Dmds.Where(d => d.Shown && d.Height > bottom && d.Height < top2)
                    // One the DMD fix put in front is drawn last as it is: the display still comes after the cabinet.
                    .Max(d => (d.Bias <= VrDmdFix.FrontBias ? 0 : d.Bias) - d.Height);
        }

        // The settings the display needs, whatever the template had: each in the template's place, and those the
        // template doesn't have (saved by an older VPX) after its own records.
        var written = new HashSet<string>();
        bool Override(string tag, ReadOnlySpan<byte> data)
        {
            switch (tag)
            {
                case "FHEI":
                    Float(tag, z);
                    break;
                case "FLAX":
                    Float(tag, x);
                    break;
                case "FLAY":
                    Float(tag, y);
                    break;
                case "FROX":
                    Float(tag, rotX);
                    break;
                case "FROY" or "FROZ":
                    Float(tag, 0f);
                    break;
                // VPX skips a flasher whose colour, opacity or intensity is 0, whatever it renders.
                case "COLR":
                    Integer(tag, 0xFFFFFF);
                    break;
                case "FALP":
                    Integer(tag, 100);
                    break;
                case "TMON" or "ADDB" or "BGLS":
                    Integer(tag, 0);
                    break;
                // No pictures, light map or links: a light map or link would set its opacity.
                case "IMAG" or "IMAB" or "LMAP" or "LINK" or "SLNK":
                    Integer(tag, 0);
                    break;
                case "FVIS":
                    Integer(tag, visible ? 1 : 0);
                    break;
                case "IDMD" or "RDMD":
                    RenderMode();
                    break;
                case "RSTL":
                    break; // written with the render mode
                case "FLDB":
                    Float(tag, depthBias);
                    break;
                case "NAME" or "LOCK" or "LAYR" or "LANR" or "LVIS":
                    if (screen.Fields.TryGetValue(tag, out var own))
                    {
                        Raw(tag, own);
                    }
                    else if (!data.IsEmpty)
                    {
                        Raw(tag, data);
                    }
                    break;
                default:
                    return false;
            }
            written.Add(tag);
            return true;
        }

        bw.Write(FlasherType);
        foreach (var (tag, offset, size) in top)
        {
            var data = t.AsSpan(offset + 8, size - 8);
            if (!Override(tag, data))
            {
                Raw(tag, data);
            }
        }
        foreach (
            var tag in new[]
            {
                "FHEI",
                "FLAX",
                "FLAY",
                "FROX",
                "FROY",
                "FROZ",
                "COLR",
                "FALP",
                "TMON",
                "ADDB",
                "IMAG",
                "IMAB",
                "FVIS",
                "FLDB",
                "NAME",
                "LOCK",
                "LAYR",
                "LANR",
                "LVIS",
            }.Where(k => !written.Contains(k))
        )
        {
            Override(tag, []);
        }
        RenderMode();
        // The screen's rectangle, as the flasher lies before its rotation: the drag points in VPX's order.
        foreach (
            var (px, py) in new[]
            {
                (x - w / 2, y - h / 2),
                (x - w / 2, y + h / 2),
                (x + w / 2, y + h / 2),
                (x + w / 2, y - h / 2),
            }
        )
        {
            BitConverter.GetBytes(px).CopyTo(point, vcenAt);
            BitConverter.GetBytes(py).CopyTo(point, vcenAt + 4);
            bw.Write(point);
        }
        bw.Write(4);
        bw.Write(Encoding.ASCII.GetBytes("ENDB"));
        bw.Flush();
        return ms.ToArray();
    }

    /// <summary>VPX sizes the backglass it adds from the table's width: 1.2 × wide, 4:3 (GameSession).</summary>
    const float AddedScale = 1.2f;

    /// <summary>The table's width (GameData's RGHT − LEFT), or null when GameData doesn't say.</summary>
    static float? TableWidth(Storage game)
    {
        if (!game.TryOpenStream("GameData", out var s) || s == null)
        {
            return null;
        }

        var d = ReadAll(s);
        float? left = null,
            right = null;
        for (var p = 0; p + 8 <= d.Length && (left == null || right == null); )
        {
            var len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                break;
            }

            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            if (tag == "LEFT" && len >= 8)
            {
                left = BitConverter.ToSingle(d, p + 8);
            }
            else if (tag == "RGHT" && len >= 8)
            {
                right = BitConverter.ToSingle(d, p + 8);
            }
            p += 4 + len;
        }
        return right is { } r && r - (left ?? 0) is var w and > 0 ? w : null;
    }

    /// <summary>
    /// The panel's four corners in table space, as VPX draws it (scale, then its translation and rotations, then
    /// its position), ordered top-left, top-right, bottom-right, bottom-left (x left to right). Null unless it's
    /// a near-planar panel with level top and bottom edges, upright or leaning back by less than 45°.
    /// <paramref name="front"/>: how far its face stands out toward the player from the plane through the corners
    /// (a box's corners average its front and back).
    /// </summary>
    static Vector3[]? PanelCorners(
        Dictionary<string, byte[]> f,
        out float front,
        bool square = false
    )
    {
        front = 0f;
        if (!f.TryGetValue("M3VN", out var vn))
        {
            return null;
        }
        var vertexCount = Int(vn);
        if (vertexCount < 4 || vertexCount > 4096)
        {
            return null;
        }

        byte[] raw;
        if (f.TryGetValue("M3CX", out var cx))
        {
            using var z = new ZLibStream(new MemoryStream(cx), CompressionMode.Decompress);
            var o = new MemoryStream();
            z.CopyTo(o);
            raw = o.ToArray();
        }
        else if (!f.TryGetValue("M3DX", out raw!))
        {
            return null;
        }
        if (raw.Length < vertexCount * 32 || !f.ContainsKey("VPOS") || !f.ContainsKey("VSIZ"))
        {
            return null;
        }

        float F(string tag, int at = 0) =>
            f.TryGetValue(tag, out var b) && b.Length >= at + 4 ? BitConverter.ToSingle(b, at) : 0f;
        Matrix4x4 Rx(string t) => Matrix4x4.CreateRotationX(F(t) * MathF.PI / 180);
        Matrix4x4 Ry(string t) => Matrix4x4.CreateRotationY(F(t) * MathF.PI / 180);
        Matrix4x4 Rz(string t) => Matrix4x4.CreateRotationZ(F(t) * MathF.PI / 180);
        var m =
            Matrix4x4.CreateScale(F("VSIZ"), F("VSIZ", 4), F("VSIZ", 8))
            * Matrix4x4.CreateTranslation(F("RTV3"), F("RTV4"), F("RTV5"))
            * Rz("RTV2")
            * Ry("RTV1")
            * Rx("RTV0")
            * Rz("RTV8")
            * Ry("RTV7")
            * Rx("RTV6")
            * Matrix4x4.CreateTranslation(F("VPOS"), F("VPOS", 4), F("VPOS", 8));
        var v = Enumerable
            .Range(0, vertexCount)
            .Select(k =>
                Vector3.Transform(
                    new Vector3(
                        BitConverter.ToSingle(raw, k * 32),
                        BitConverter.ToSingle(raw, k * 32 + 4),
                        BitConverter.ToSingle(raw, k * 32 + 8)
                    ),
                    m
                )
            )
            .ToList();
        if (v.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)))
        {
            return null;
        }

        // 4 lets through a panel turned a fraction of a degree (Transformers' 0.1°).
        var tolerance = square ? 1f : 4f;
        const float PlanarityTolerance = 10f; // VPX screen meshes can include shallow modeled curvature.
        var minX = v.Min(p => p.X);
        var maxX = v.Max(p => p.X);
        var bottomZ = v.Min(p => p.Z);
        var topZ = v.Max(p => p.Z);
        Vector3 Corner(float x, float z)
        {
            var matches = v.Where(p => MathF.Abs(p.X - x) <= tolerance && MathF.Abs(p.Z - z) <= tolerance)
                .ToArray();
            return matches.Length == 0
                ? new(float.NaN)
                : new(
                    matches.Average(p => p.X),
                    matches.Average(p => p.Y),
                    matches.Average(p => p.Z)
                );
        }
        var topLeft = Corner(minX, topZ);
        var topRight = Corner(maxX, topZ);
        var bottomRight = Corner(maxX, bottomZ);
        var bottomLeft = Corner(minX, bottomZ);
        if (
            float.IsNaN(topLeft.X)
            || float.IsNaN(topRight.X)
            || float.IsNaN(bottomRight.X)
            || float.IsNaN(bottomLeft.X)
            || MathF.Abs(topLeft.Z - topRight.Z) > tolerance
            || MathF.Abs(bottomLeft.Z - bottomRight.Z) > tolerance
            || MathF.Abs(topLeft.Y - topRight.Y) > tolerance
            || MathF.Abs(bottomLeft.Y - bottomRight.Y) > tolerance
            || MathF.Abs(topLeft.X - bottomLeft.X) > tolerance
            || MathF.Abs(topRight.X - bottomRight.X) > tolerance
            || topRight.X - topLeft.X < 100
            || topLeft.Z - bottomLeft.Z < 100
            || MathF.Abs(bottomLeft.Y - topLeft.Y) > topLeft.Z - bottomLeft.Z
        )
        {
            return null;
        }

        var height = topLeft.Z - bottomLeft.Z;
        front = 0f;
        foreach (var point in v)
        {
            var vertical = (topLeft.Z - point.Z) / height;
            var expectedY = topLeft.Y + vertical * (bottomLeft.Y - topLeft.Y);
            if (MathF.Abs(point.Y - expectedY) > PlanarityTolerance)
            {
                return null;
            }
            front = MathF.Max(front, point.Y - expectedY);
        }

        return [topLeft, topRight, bottomRight, bottomLeft];
    }

    /// <summary>An item's own records (first of each tag), up to its first drag point or the end.</summary>
    static Dictionary<string, byte[]> TopFields(byte[] d)
    {
        var fields = new Dictionary<string, byte[]>();
        for (var p = 4; p + 8 <= d.Length; )
        {
            var len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                break;
            }

            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            if (tag is "DPNT" or "ENDB")
            {
                break;
            }

            fields.TryAdd(tag, d[(p + 8)..(p + 4 + len)]);
            p += 4 + len;
        }
        return fields;
    }

    /// <summary>NAME: a game item's is UTF-16 (its length in bytes first), an image's is 8-bit.</summary>
    static string Name(Dictionary<string, byte[]> f)
    {
        if (!f.TryGetValue("NAME", out var b) || b.Length < 4)
        {
            return "";
        }

        var n = Math.Clamp(BitConverter.ToInt32(b, 0), 0, b.Length - 4);
        var bytes = b.AsSpan(4, n);
        return n >= 2 && bytes[1] == 0
            ? Encoding.Unicode.GetString(bytes)
            : Encoding.Latin1.GetString(bytes);
    }

    static int Int(byte[] b) => b.Length >= 4 ? BitConverter.ToInt32(b, 0) : 0;

    /// <summary>An 8-bit string field (IMAG): its length first.</summary>
    static string Text(Dictionary<string, byte[]> f, string tag) =>
        f.TryGetValue(tag, out var b) && b.Length >= 4
            ? Encoding.Latin1.GetString(
                b,
                4,
                Math.Clamp(BitConverter.ToInt32(b, 0), 0, b.Length - 4)
            )
            : "";

    /// <summary>
    /// The picture VPX 10.8 swapped for the backglass on a VR cabinet's screen (the VPVR capture). VPX 10.9 turns a
    /// part showing it into a backglass display, but only a part that isn't a 3D mesh: Rocky Legends' screen is a
    /// mesh, so it just shows its placeholder, plain black.
    /// </summary>
    const string CaptureImage = "backglassimage";

    static byte[] ReadAll(Stream s)
    {
        using (s)
        {
            var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
    }

    /// <summary>
    /// What a flasher has of the members a script may use on a primitive: anything else (Image, Z, Size_X,
    /// BlendDisableLighting…) would stop the script with "Object doesn't support this property or method" once the
    /// screen is a flasher.
    /// </summary>
    static readonly HashSet<string> FlasherMembers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Name",
        "X",
        "Y",
        "Height",
        "RotX",
        "RotY",
        "RotZ",
        "Color",
        "Opacity",
        "IntensityScale",
        "ModulateVsAdd",
        "Visible",
        "DepthBias",
        "TimerEnabled",
        "TimerInterval",
        "UserValue",
        "ImageA",
        "ImageB",
        "DisplayTexture",
        "AddBlend",
        "Filter",
        "Amount",
    };

    /// <summary>
    /// Whether the script only uses the screen in ways a flasher of its name supports: members by its name, by a
    /// collection it's in (<c>For Each x In coll</c>, <c>coll(i)</c>), none outside <see cref="FlasherMembers"/>,
    /// and no <c>With</c> block on it (its members aren't followed there).
    /// </summary>
    public static bool ScriptKeepsWorking(
        string script,
        string screen,
        IReadOnlyCollection<string> collections
    )
    {
        var code = ScriptText.WithoutComments(script);
        bool Fine(string pattern) =>
            Regex
                .Matches(code, pattern, RegexOptions.IgnoreCase)
                .All(m => FlasherMembers.Contains(m.Groups["m"].Value));
        var name = Regex.Escape(screen);
        if (
            !Fine($@"(?<![\w.]){name}\s*\.\s*(?<m>\w+)")
            || Regex.IsMatch(code, $@"(?im)^\s*With\s+{name}\s*$")
        )
        {
            return false;
        }
        foreach (var coll in collections.Select(Regex.Escape))
        {
            if (!Fine($@"(?<![\w.]){coll}\s*\([^()\r\n]*\)\s*\.\s*(?<m>\w+)"))
            {
                return false;
            }
            foreach (
                Match each in Regex.Matches(
                    code,
                    $@"For\s+Each\s+(?<v>\w+)\s+In\s+{coll}\b",
                    RegexOptions.IgnoreCase
                )
            )
            {
                // Loop variables are reused across loops; any use of the name is counted, to be safe.
                if (!Fine($@"(?<![\w.]){Regex.Escape(each.Groups["v"].Value)}\s*\.\s*(?<m>\w+)"))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>The names of the table's collections (GameStg/Collection<i>n</i>) holding the item.</summary>
    static List<string> Collections(Storage game, string item)
    {
        var found = new List<string>();
        for (var i = 0; game.TryOpenStream("Collection" + i, out var s) && s != null; i++)
        {
            var d = ReadAll(s);
            string? name = null;
            var holds = false;
            for (var p = 0; p <= d.Length - 8; )
            {
                var len = BitConverter.ToInt32(d, p);
                if (len < 4 || len > d.Length - p - 4)
                {
                    break;
                }
                var tag = Encoding.ASCII.GetString(d, p + 4, 4);
                if (tag == "ENDB")
                {
                    break;
                }
                if (tag is "NAME" or "ITEM")
                {
                    var text = Name(new() { ["NAME"] = d[(p + 8)..(p + 4 + len)] });
                    if (tag == "NAME")
                    {
                        name = text;
                    }
                    else if (text.Equals(item, StringComparison.OrdinalIgnoreCase))
                    {
                        holds = true;
                    }
                }
                p += 4 + len;
            }
            if (holds && !string.IsNullOrEmpty(name))
            {
                found.Add(name);
            }
        }
        return found;
    }

    [GeneratedRegex(@"(?im)^[ \t]*Option[ \t]+Explicit\b[^\r\n]*(?:\r?\n|$)")]
    private static partial Regex OptionExplicitRegex();

    /// <summary>The name VPX gives the backglass it adds: "vr_backglass", or with three digits ("vr_backglass001").</summary>
    [GeneratedRegex(@"^vr_backglass(?:\d{3})?$", RegexOptions.IgnoreCase)]
    private static partial Regex AddedName();

    /// <summary>"BGDark", "VR_BG_Dark".</summary>
    [GeneratedRegex(@"^(?:VR_?)?BG_?Dark$", RegexOptions.IgnoreCase)]
    private static partial Regex DarkArtName();

    [GeneratedRegex(@"^VR_?Backglass_?Flasher$", RegexOptions.IgnoreCase)]
    private static partial Regex StandingArtName();

    /// <summary>"PinCab_Backglass", "VRCab_Backglass", "VR_Backglass", "Primary_Backglass", "Primary_backglass01", "Primary_Backglass_no_grill".</summary>
    [GeneratedRegex(
        @"^(?:PinCab|VRCab|VR|Primary)_?Backglass\d*(?:_no_?grill)?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex PanelName();
}
