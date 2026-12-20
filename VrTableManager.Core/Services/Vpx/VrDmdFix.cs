using System.Text;
using OpenMcdf;

namespace VrTableManager.Services;

/// <summary>
/// Fixes VR tables whose cabinet DMD showed the PuP pack's FullDMD under VPX 10.8.0 and shows nothing under
/// 10.8.1 (vpinball/vpinball#4226). In 10.8.0 such a flasher was just marked "DMD" (IDMD) and VPX captured the
/// PuP window onto it; 10.8.1 dropped the capture and doesn't convert old tables. The fix is the editor's own
/// one: render mode External Renderer (RDMD = 4) showing the Score View window (RSTL = 2), which is where
/// the PinUP Player plugin draws the FullDMD (screen 5).
/// <para>
/// Only flashers with the old DMD flag that show the PuP pack are touched (see <see cref="Find"/>), so a
/// table's PinMAME/FlexDMD display is left alone. The original file is kept next to the table as <c>&lt;table&gt;.vpx.dmdfix.bak</c>
/// (not .vpx, so it isn't mistaken for a second table). From file version 10.0 on, VPX's integrity hash
/// doesn't cover GameItem streams, so the patched table loads without a warning.
/// </para>
/// <para>
/// The same fix, backup and undo cover a VR cabinet's backglass screen that no longer works in VPX 10.9: its GameItem is
/// replaced with a backglass display of its size (<see cref="VrBackglass.FindScreen"/>). The item count, which
/// GameData holds under the hash, doesn't change. That screen shows a PuP pack's backglass or the table's
/// .directb2s.
/// </para>
/// </summary>
public static class VrDmdFix
{
    const int FlasherType = 20;
    const int ExtRender = 4; // FlasherData::EXT_RENDER
    const int ScoreView = 2; // VPXWINDOW_ScoreView
    const float FrontBias = -10000f; // FlasherData depth bias that draws it in front (TNA's VR_DMD has it)
    public const string BackupSuffix = ".dmdfix.bak";

    /// <summary>A part the fix changes.</summary>
    /// <param name="Backglass">
    /// A cabinet screen made for VPX 10.8's backglass, which the fix replaces with a backglass display
    /// (<see cref="VrBackglass.FindScreen"/>); otherwise a PuP DMD flasher, which gets the 10.8.1 setting.
    /// </param>
    public record Flasher(int Item, string Name, bool Backglass = false);

    public static string BackupPath(string vpx) => vpx + BackupSuffix;

    public static bool HasBackup(string vpx) => File.Exists(BackupPath(vpx));

    /// <summary>
    /// The flashers that need the fix (empty when none, or the file can't be read). A flasher named like
    /// "...PUP..." always does. One with another name ("VR_DMD", as in Total Nuclear Annihilation) does only when
    /// the script shows PuP is the only thing that could have drawn on it: it uses PinUP Player, no PinMAME, and
    /// no FlexDMD/UltraDMD that's switched on. Otherwise it's the table's own DMD, which 10.8.1 still shows.
    /// "VRI_DMD" (Dark Princess) is the exception: a FlexDMD fallback in the script doesn't make it the table's own.
    /// <para>
    /// After them, with <paramref name="backglass"/>, the cabinet's backglass screen when it needs the fix too
    /// (<see cref="VrBackglass.FindScreen"/>, which <paramref name="backglassFile"/> goes to). Without
    /// <paramref name="dmds"/> no DMD flasher is listed: nothing would draw on it.
    /// </para>
    /// </summary>
    public static IReadOnlyList<Flasher> Find(
        string vpx,
        bool backglass = true,
        bool dmds = true,
        bool backglassFile = true
    )
    {
        var found = dmds ? FindDmds(vpx) : [];
        return backglass && VrBackglass.FindScreen(vpx, backglassFile) is { } screen
            ? [.. found, new Flasher(screen.Item, screen.Name, Backglass: true)]
            : found;
    }

    static IReadOnlyList<Flasher> FindDmds(string vpx)
    {
        List<Flasher> named = [],
            other = [];
        try
        {
            using var root = RootStorage.OpenRead(vpx);
            var game = root.OpenStorage("GameStg");
            for (int i = 0; game.TryOpenStream("GameItem" + i, out var s) && s != null; i++)
            {
                using (s)
                {
                    var d = ReadAll(s);
                    if (IsOldDmd(d, out var name))
                    {
                        (
                            name.Contains("pup", StringComparison.OrdinalIgnoreCase) ? named : other
                        ).Add(new(i, name));
                    }
                }
            }
        }
        catch (Exception)
        {
            return [];
        }
        if (other.Count == 0)
        {
            return named;
        }
        // Reading the script means reading the whole file, so only when there's a flasher it would decide.
        var script = RomDetector.Inspect(vpx);
        IEnumerable<Flasher> eligible = script is { UsesPup: true, UsesPinMame: false }
            ? script.UsesOwnDmd
                ? other.Where(f => f.Name.Equals("VRI_DMD", StringComparison.OrdinalIgnoreCase))
                : other
            : [];
        return [.. named, .. eligible.OrderBy(f => f.Item)];
    }

    /// <summary>
    /// Backs the table up and patches what <see cref="Find"/> lists with the same <paramref name="dmds"/> and
    /// <paramref name="backglassFile"/>. A backup of this table from before an earlier fix is kept
    /// (<see cref="BackupIsOriginal"/>); any other is replaced (a table update brings a new original). Works on a
    /// copy that replaces the table only when every write went through.
    /// </summary>
    public static IReadOnlyList<Flasher> Apply(
        string vpx,
        bool dmds = true,
        bool backglassFile = true
    )
    {
        var flashers = Find(vpx, dmds: dmds, backglassFile: backglassFile);
        if (flashers.Count == 0)
        {
            return flashers;
        }

        // The backup is written only once the patched copy checks out: a fix that fails leaves no backup behind.
        var keepBackup = BackupIsOriginal(vpx);
        var tmp = vpx + ".dmdfix.tmp";
        File.Copy(vpx, tmp, overwrite: true);
        try
        {
            using (var root = RootStorage.Open(tmp, FileMode.Open, FileAccess.ReadWrite))
            {
                var game = root.OpenStorage("GameStg");
                foreach (var f in flashers)
                {
                    var patched = f.Backglass
                        ? VrBackglass.ScreenFlasher(game, f.Item)
                            ?? throw new InvalidOperationException(
                                $"couldn't make a backglass display for \"{f.Name}\""
                            )
                        : null;
                    using var s = game.OpenStream("GameItem" + f.Item);
                    patched ??= Patch(ReadAll(s));
                    s.Position = 0;
                    s.SetLength(patched.Length);
                    s.Write(patched, 0, patched.Length);
                }
                root.Flush();
            }
            if (FindDmds(tmp).Any(left => flashers.Any(f => f.Item == left.Item)))
            {
                throw new InvalidOperationException(
                    "the patched table still has the old DMD setting"
                );
            }
            if (flashers.Any(f => f.Backglass) && !VrBackglass.HasOwnDisplay(tmp))
            {
                throw new InvalidOperationException("the patched table has no backglass display");
            }

            if (!keepBackup)
            {
                File.Copy(vpx, BackupPath(vpx), overwrite: true);
            }
            SafeFile.MoveReplacing(tmp, vpx);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                File.Delete(tmp);
            }
        }
        return flashers;
    }

    /// <summary>Puts the backed-up original back.</summary>
    public static void Undo(string vpx) => File.Move(BackupPath(vpx), vpx, overwrite: true);

    /// <summary>
    /// Whether the backup is this table's original: the same version of the table (GameData), differing from it
    /// only in parts this fix changed, at least one. Then a part still to be fixed was left alone at the time, and
    /// the backup is what Undo puts back. Otherwise the table was updated since, and the backup is an older version.
    /// </summary>
    public static bool BackupIsOriginal(string vpx) =>
        HasBackup(vpx)
        && SameGameData(vpx, BackupPath(vpx))
        && DiffersOnlyByFix(BackupPath(vpx), vpx);

    static bool DiffersOnlyByFix(string original, string vpx)
    {
        try
        {
            using var before = RootStorage.OpenRead(original);
            using var after = RootStorage.OpenRead(vpx);
            var a = before.OpenStorage("GameStg");
            var b = after.OpenStorage("GameStg");
            var changed = false;
            for (var i = 0; ; i++)
            {
                var was = Item(a, i);
                var now = Item(b, i);
                if (was == null || now == null)
                {
                    return changed && was == null && now == null;
                }
                if (was.AsSpan().SequenceEqual(now))
                {
                    continue;
                }
                var fix = IsOldDmd(was, out _)
                    ? now.AsSpan().SequenceEqual(Patch(was))
                        || now.AsSpan().SequenceEqual(Patch(was, inFront: false))
                    : VrBackglass.IsScreenFix(was, now);
                if (!fix)
                {
                    return false;
                }
                changed = true;
            }
        }
        catch (Exception)
        {
            return false;
        }

        static byte[]? Item(Storage game, int i)
        {
            if (!game.TryOpenStream("GameItem" + i, out var s) || s == null)
            {
                return null;
            }
            using (s)
            {
                return ReadAll(s);
            }
        }
    }

    /// <summary>
    /// Whether two table files have the same GameData (the script and the table's settings): the same version of
    /// the table, whatever the DMD fix changed in its items. An update changes its script or settings.
    /// </summary>
    static bool SameGameData(string a, string b)
    {
        try
        {
            static byte[] Data(string vpx)
            {
                using var root = RootStorage.OpenRead(vpx);
                using var s = root.OpenStorage("GameStg").OpenStream("GameData");
                return ReadAll(s);
            }
            return Data(a).AsSpan().SequenceEqual(Data(b));
        }
        catch (Exception)
        {
            return false;
        }
    }

    static byte[] ReadAll(Stream s)
    {
        var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    record struct Record(int Offset, int Size, string Tag);

    /// <summary>
    /// The item's own records, up to the first drag point: a flasher's DPNT records are followed by nested
    /// point records (and their own ENDB), which aren't the flasher's settings.
    /// </summary>
    static List<Record> TopRecords(byte[] d)
    {
        var list = new List<Record>();
        for (int p = 4; p + 8 <= d.Length; )
        {
            int len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                break;
            }

            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            if (tag is "DPNT" or "ENDB")
            {
                break;
            }

            list.Add(new(p, 4 + len, tag));
            p += 4 + len;
        }
        return list;
    }

    /// <summary>A flasher marked "DMD" the 10.8.0 way (IDMD), with no 10.8.1 render mode yet.</summary>
    static bool IsOldDmd(byte[] d, out string name)
    {
        name = "";
        if (d.Length < 4 || BitConverter.ToInt32(d, 0) != FlasherType)
        {
            return false;
        }

        bool dmd = false,
            modern = false;
        foreach (var r in TopRecords(d))
        {
            var data = r.Offset + 8;
            switch (r.Tag)
            {
                case "NAME" when r.Size >= 12:
                    var n = BitConverter.ToInt32(d, data);
                    name = Encoding.Unicode.GetString(
                        d,
                        data + 4,
                        Math.Clamp(n * 2, 0, r.Size - 12)
                    );
                    break;
                case "IDMD" when r.Size == 12:
                    dmd = BitConverter.ToInt32(d, data) != 0;
                    break;
                case "RDMD":
                    modern = true;
                    break;
            }
        }
        return dmd && !modern;
    }

    /// <summary>Whether a flasher of the table shows Score View through an External Renderer: what the fix sets up.</summary>
    public static bool HasScoreViewDmd(string vpx)
    {
        try
        {
            using var root = RootStorage.OpenRead(vpx);
            var game = root.OpenStorage("GameStg");
            for (int i = 0; game.TryOpenStream("GameItem" + i, out var s) && s != null; i++)
            {
                using (s)
                {
                    var d = ReadAll(s);
                    if (d.Length < 4 || BitConverter.ToInt32(d, 0) != FlasherType)
                    {
                        continue;
                    }

                    int mode = -1,
                        window = -1;
                    foreach (var r in TopRecords(d).Where(r => r.Size == 12))
                    {
                        if (r.Tag == "RDMD")
                        {
                            mode = BitConverter.ToInt32(d, r.Offset + 8);
                        }
                        else if (r.Tag == "RSTL")
                        {
                            window = BitConverter.ToInt32(d, r.Offset + 8);
                        }
                    }
                    if (mode == ExtRender && window == ScoreView)
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>IDMD → RDMD = External Renderer, RSTL = Score View, plus the depth bias that draws it in front (what earlier versions left out: <paramref name="inFront"/> false); everything else byte for byte.</summary>
    static byte[] Patch(byte[] d, bool inFront = true)
    {
        var records = TopRecords(d);
        var idmd = records.First(r => r.Tag == "IDMD");
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int p = 0;
        foreach (
            var r in records.Where(r => r.Tag is "IDMD" or "RSTL" || (inFront && r.Tag == "FLDB"))
        )
        {
            w.Write(d, p, r.Offset - p);
            if (r == idmd)
            {
                WriteInt(w, "RDMD", ExtRender);
                WriteInt(w, "RSTL", ScoreView);
            }
            else if (
                r.Tag == "FLDB"
                && r.Size == 12
                && BitConverter.ToSingle(d, r.Offset + 8) > FrontBias
            )
            {
                // Drawn in front of the cabinet's DMD backing: the plugin's display is depth-tested, and a DMD
                // behind a box (Die Hard Trilogy's VRDMDBacking) stays black at the default bias.
                w.Write(8);
                w.Write(Encoding.ASCII.GetBytes("FLDB"));
                w.Write(FrontBias);
            }
            else if (r.Tag == "FLDB")
            {
                w.Write(d, r.Offset, r.Size);
            }
            p = r.Offset + r.Size;
        }
        w.Write(d, p, d.Length - p);
        return ms.ToArray();
    }

    static void WriteInt(BinaryWriter w, string tag, int value)
    {
        w.Write(8);
        w.Write(Encoding.ASCII.GetBytes(tag));
        w.Write(value);
    }

    /// <summary>VPX builds before 10.8.1 don't know RDMD: the patch would turn the DMD into a plain flasher there.</summary>
    public static bool EngineSupportsFix(string? installedTag) =>
        installedTag != null
        && System.Version.TryParse(installedTag.TrimStart('v').Split('-')[0], out var v)
        && v >= new System.Version(10, 8, 1);
}
