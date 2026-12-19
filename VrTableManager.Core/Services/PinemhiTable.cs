using System.Text;
using System.Text.Json;
using OpenMcdf;

namespace VrTableManager.Services;

/// <summary>
/// The in-table PINemHi leaderboard panel's part of the table file: a flasher the script draws on
/// (<see cref="PinemhiPanel"/>), and an explicit source on the table's own DMD flashers, without which the script's
/// picture would replace the game's DMD. VPX loads as many items as GameData says and checks a hash that covers
/// GameData, so both the count and the hash are written too.
/// <para>
/// A copy of the table as it was is kept beside it (<c>.pinemhi.bak</c>). <see cref="Remove"/> puts it back when
/// the table hasn't changed since, and otherwise takes out only what was added here, so a DMD fix made since stays.
/// </para>
/// </summary>
public static class PinemhiTable
{
    public const string PanelName = "VrtmPinemhiPanel";
    public const string BackupSuffix = ".pinemhi.bak";
    const string NoteSuffix = ".pinemhi.json";
    const string DmdSource = "ctrl://PinMAME/display?id=0";
    const int FlasherType = 20;

    public static string BackupPath(string vpx) => vpx + BackupSuffix;

    static string NotePath(string vpx) => vpx + NoteSuffix;

    /// <summary>A DMD flasher as it was, to put back.</summary>
    sealed record Sourced(string Name, byte[] Before);

    sealed record Note(List<Sourced> Flashers, long Size, DateTime Written);

    /// <summary>Where the script puts the panel, from the table's own size and slope.</summary>
    public sealed record Geometry(float Width, float Length, float Slope);

    public static bool HasPanel(string vpx)
    {
        try
        {
            using var root = RootStorage.OpenRead(vpx);
            return Items(root.OpenStorage("GameStg")).Any(x => IsOurs(x.Data));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The table's untouched original, when this class kept one and the table still has its panel (a replaced
    /// file doesn't, and its old backup says nothing about it); else null.
    /// </summary>
    public static string? Original(string vpx) =>
        File.Exists(BackupPath(vpx)) && HasPanel(vpx) ? BackupPath(vpx) : null;

    /// <summary>
    /// Why this table gets no panel, or null when it can have one. The panel is only safe where the game's DMD is
    /// PinMAME's, shown on flashers: anything the script or the PuP fix draws itself would be taken over.
    /// </summary>
    public static string? Blocker(string vpx)
    {
        var info = RomDetector.Inspect(vpx);
        if (!info.UsesPinMame)
        {
            return "the table doesn't run a PinMAME ROM";
        }

        if (info.UsesOwnDmd)
        {
            return "the table draws the DMD itself (FlexDMD or UltraDMD)";
        }

        var code = ScriptText.WithoutComments(RomAudio.Script(vpx));
        if (
            code.Contains("DMDPixels", StringComparison.OrdinalIgnoreCase)
            || code.Contains("DMDColoredPixels", StringComparison.OrdinalIgnoreCase)
        )
        {
            return "the table's script fills its DMD itself";
        }

        if (VrDmdFix.Find(vpx, backglass: false).Count > 0)
        {
            return "its DMD is drawn by the PuP pack";
        }

        using var root = RootStorage.OpenRead(vpx);
        var game = root.OpenStorage("GameStg");
        var dmds = 0;
        foreach (var (_, d) in Items(game))
        {
            if (!IsFlasher(d))
            {
                continue;
            }

            if (Name(d).Equals("PinEmHiFlasher", StringComparison.OrdinalIgnoreCase))
            {
                return "the table has a PINemHi panel built in";
            }

            var mode = Int(d, "RDMD");
            if (mode is > 1 && Int(d, "RSTL") is 2)
            {
                return "its DMD is drawn by VPX's Score View";
            }

            if (mode == 1 || (mode == null && Int(d, "IDMD") is not (null or 0)))
            {
                dmds++;
            }
        }

        return dmds == 0 ? "no DMD flasher was found (an alphanumeric table has none)" : null;
    }

    /// <summary>
    /// Adds the panel and sources the DMD flashers. Nothing is written unless the table's hash can be reproduced
    /// first; the change is made on a copy that replaces the table only when all of it went through.
    /// </summary>
    public static void Add(string vpx)
    {
        if (HasPanel(vpx))
        {
            return;
        }

        VerifyHash(vpx);
        var tmp = vpx + ".pinemhi.tmp";
        try
        {
            File.Copy(vpx, tmp, overwrite: true);
            List<Sourced> sourced = [];
            using (var root = RootStorage.Open(tmp, FileMode.Open, FileAccess.ReadWrite))
            {
                var game = root.OpenStorage("GameStg");
                var items = Items(game).ToList();
                var gameData = Read(game, "GameData")!;
                var count = Count(gameData);
                if (BitConverter.ToInt32(gameData, count) != items.Count)
                {
                    throw new InvalidDataException(
                        "the table's item count doesn't match its items"
                    );
                }

                foreach (var (stream, d) in items)
                {
                    if (IsFlasher(d) && WithSource(d) is { } patched)
                    {
                        sourced.Add(new(Name(d), d));
                        Write(game, stream, patched);
                    }
                }

                using (var s = game.CreateStream("GameItem" + items.Count))
                {
                    s.Write(Panel());
                }

                BitConverter.GetBytes(items.Count + 1).CopyTo(gameData, count);
                Write(game, "GameData", gameData);
                root.Flush();
            }

            Rehash(tmp);
            VerifyHash(tmp);

            // Always a copy of its own: a DMD fix's backup may be from an older file of the same name.
            File.Copy(vpx, BackupPath(vpx), overwrite: true);
            // Noted before the move (which keeps size and time), so a crash between leaves the way back known.
            var written = new FileInfo(tmp);
            File.WriteAllText(
                NotePath(vpx),
                JsonSerializer.Serialize(
                    new Note(sourced, written.Length, written.LastWriteTimeUtc)
                )
            );
            File.Move(tmp, vpx, overwrite: true);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    /// <summary>Takes the panel and the DMD sources out again; does nothing to a table without the panel.</summary>
    public static bool Remove(string vpx)
    {
        if (!HasPanel(vpx))
        {
            File.Delete(NotePath(vpx));
            return false;
        }

        var note = ReadNote(vpx);
        var file = new FileInfo(vpx);
        if (
            note != null
            && File.Exists(BackupPath(vpx))
            && note.Size == file.Length
            && note.Written == file.LastWriteTimeUtc
        )
        {
            // Untouched since: the original goes back byte for byte.
            File.Move(BackupPath(vpx), vpx, overwrite: true);
            File.Delete(NotePath(vpx));
            return true;
        }

        VerifyHash(vpx);
        var tmp = vpx + ".pinemhi.tmp";
        try
        {
            File.Copy(vpx, tmp, overwrite: true);
            using (var root = RootStorage.Open(tmp, FileMode.Open, FileAccess.ReadWrite))
            {
                var game = root.OpenStorage("GameStg");
                var items = Items(game).ToList();
                var ours = items.FindIndex(x => IsOurs(x.Data));
                foreach (var (stream, d) in items)
                {
                    var before = note?.Flashers.FirstOrDefault(f =>
                        IsFlasher(d) && f.Name == Name(d) && Text(d, "LINK") == DmdSource
                    );
                    if (before != null)
                    {
                        Write(game, stream, before.Before);
                    }
                }

                items = Items(game).ToList(); // as restored: the one moved below may be among them

                // Items are numbered without gaps: the last one takes the panel's place.
                if (ours != items.Count - 1)
                {
                    Write(game, items[ours].Stream, items[^1].Data);
                }

                game.Delete(items[^1].Stream);
                var gameData = Read(game, "GameData")!;
                BitConverter.GetBytes(items.Count - 1).CopyTo(gameData, Count(gameData));
                Write(game, "GameData", gameData);
                root.Flush();
            }

            Rehash(tmp);
            VerifyHash(tmp);
            File.Move(tmp, vpx, overwrite: true);
            File.Delete(NotePath(vpx));
            // A DMD fix applied over the panel kept a copy with the panel in it. The copy from before the panel is
            // the file as it was before the fix, so it takes that place.
            if (
                VrDmdFix.HasBackup(vpx)
                && File.Exists(BackupPath(vpx))
                && HasPanel(VrDmdFix.BackupPath(vpx))
            )
            {
                File.Move(BackupPath(vpx), VrDmdFix.BackupPath(vpx), overwrite: true);
            }
        }
        finally
        {
            File.Delete(tmp);
        }

        return true;
    }

    /// <summary>The table file was replaced or removed: what was kept for the old one goes.</summary>
    public static void Forget(string vpx)
    {
        File.Delete(BackupPath(vpx));
        File.Delete(NotePath(vpx));
    }

    /// <summary>The table file moved or was copied: what's kept beside it follows.</summary>
    public static void Keep(string from, string to, bool move)
    {
        foreach (var suffix in new[] { BackupSuffix, NoteSuffix })
        {
            if (!File.Exists(from + suffix))
            {
                File.Delete(to + suffix);
            }
            else if (move)
            {
                File.Move(from + suffix, to + suffix, overwrite: true);
            }
            else
            {
                File.Copy(from + suffix, to + suffix, overwrite: true);
            }
        }
    }

    public static Geometry ReadGeometry(string vpx)
    {
        using var root = RootStorage.OpenRead(vpx);
        var d = Read(root.OpenStorage("GameStg"), "GameData")!;
        float Value(string tag, float otherwise) =>
            Records(d, 0).FirstOrDefault(r => r.Tag == tag) is { Tag: not null } r
                ? BitConverter.ToSingle(d, r.Data)
                : otherwise;
        return new Geometry(
            Value("RGHT", 952),
            Value("BOTM", 2162),
            (Value("SLPX", 6) + Value("SLOP", 6)) / 2
        );
    }

    static Note? ReadNote(string vpx)
    {
        try
        {
            return File.Exists(NotePath(vpx))
                ? JsonSerializer.Deserialize<Note>(File.ReadAllText(NotePath(vpx)))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- Table records ----

    /// <summary>A record: int length (tag and data), 4-byte tag, data. CODE says 4 and is followed by int + script.</summary>
    readonly record struct Rec(string Tag, int Start, int Data, int End);

    static IEnumerable<Rec> Records(byte[] d, int from)
    {
        for (var p = from; p + 8 <= d.Length; )
        {
            var len = BitConverter.ToInt32(d, p);
            if (len < 4 || len > d.Length - p - 4)
            {
                throw new InvalidDataException("unreadable record in the table file");
            }

            var tag = Encoding.ASCII.GetString(d, p + 4, 4);
            var data = p + 8;
            var end = p + 4 + len;
            if (tag == "CODE")
            {
                var script = BitConverter.ToInt32(d, data);
                data += 4;
                end = data + script;
            }

            yield return new(tag, p, data, end);
            p = end;
        }
    }

    static bool IsFlasher(byte[] d) => d.Length >= 4 && BitConverter.ToInt32(d, 0) == FlasherType;

    // An item's own settings come before its drag points, whose records repeat some tags.
    static IEnumerable<Rec> Settings(byte[] item) =>
        Records(item, 4).TakeWhile(r => r.Tag is not ("DPNT" or "ENDB"));

    static int? Int(byte[] item, string tag)
    {
        foreach (var r in Settings(item))
        {
            if (r.Tag == tag)
            {
                return BitConverter.ToInt32(item, r.Data);
            }
        }

        return null;
    }

    static string Text(byte[] item, string tag)
    {
        foreach (var r in Settings(item))
        {
            if (r.Tag == tag)
            {
                return Encoding.Latin1.GetString(
                    item,
                    r.Data + 4,
                    BitConverter.ToInt32(item, r.Data)
                );
            }
        }

        return "";
    }

    static string Name(byte[] item)
    {
        foreach (var r in Settings(item))
        {
            if (r.Tag == "NAME")
            {
                return Encoding.Unicode.GetString(
                    item,
                    r.Data + 4,
                    BitConverter.ToInt32(item, r.Data)
                );
            }
        }

        return "";
    }

    static bool IsOurs(byte[] d) => IsFlasher(d) && Name(d) == PanelName;

    /// <summary>The flasher with PinMAME's display as its source, or null when it isn't a DMD that needs it.</summary>
    static byte[]? WithSource(byte[] d)
    {
        var mode = Int(d, "RDMD");
        var dmd = mode == 1 || (mode == null && Int(d, "IDMD") is not (null or 0));
        if (!dmd || Text(d, "LINK").Length > 0)
        {
            return null;
        }

        using var result = new MemoryStream();
        result.Write(d, 0, 4);
        var added = false;
        foreach (var r in Records(d, 4))
        {
            if (!added && r.Tag is "DPNT" or "ENDB")
            {
                if (mode == null)
                {
                    result.Write(Record("RDMD", BitConverter.GetBytes(1))); // DMD
                    result.Write(Record("RSTL", BitConverter.GetBytes(0))); // Legacy VPX look
                }

                result.Write(Record("LINK", LatinString(DmdSource)));
                added = true;
            }

            // The 10.8.0 "DMD" flag gives way to the render mode; an empty source gives way to ours.
            if (!added && (r.Tag == "LINK" || (mode == null && r.Tag is "IDMD" or "RSTL")))
            {
                continue;
            }

            result.Write(d, r.Start, r.End - r.Start);
        }

        return result.ToArray();
    }

    static byte[] Record(string tag, byte[] data) =>
        [.. BitConverter.GetBytes(4 + data.Length), .. Encoding.ASCII.GetBytes(tag), .. data];

    static byte[] LatinString(string s) =>
        [.. BitConverter.GetBytes(s.Length), .. Encoding.Latin1.GetBytes(s)];

    /// <summary>The panel flasher, hidden until the script shows it; the script also sets where it stands.</summary>
    static byte[] Panel()
    {
        static byte[] Float(float v) => BitConverter.GetBytes(v);
        static byte[] Whole(int v) => BitConverter.GetBytes(v);
        static byte[] Wide(string s) =>
            [.. BitConverter.GetBytes(s.Length * 2), .. Encoding.Unicode.GetBytes(s)];

        var item = new MemoryStream();
        void Add(string tag, byte[] data) => item.Write(Record(tag, data));
        item.Write(Whole(FlasherType));
        Add("FHEI", Float(500));
        Add("FLAX", Float(-600));
        Add("FLAY", Float(1300));
        Add("FROX", Float(-90));
        Add("FROY", Float(0));
        Add("FROZ", Float(0));
        Add("COLR", Whole(0x0028_28FF)); // red (0x00BBGGRR)
        Add("TMON", Whole(0));
        Add("TMIN", Whole(100));
        Add("NAME", Wide(PanelName));
        Add("IMAG", Whole(0));
        Add("IMAB", Whole(0));
        Add("FALP", Whole(100));
        Add("MOVA", Float(1));
        Add("FVIS", Whole(0));
        Add("DSPT", Whole(0));
        Add("ADDB", Whole(0));
        Add("IDMD", Whole(1));
        Add("FLDB", Float(0));
        Add("ALGN", Whole(1));
        Add("FILT", Whole(2));
        Add("FIAM", Whole(100));
        Add("LOCK", Whole(0));
        Add("LVIS", Whole(1));
        foreach (
            var (x, y) in new[] { (-900f, 1138f), (-900f, 1462f), (-300f, 1462f), (-300f, 1138f) }
        )
        {
            Add("DPNT", []);
            Add("VCEN", [.. Float(x), .. Float(y)]);
            Add("POSZ", Float(0));
            Add("SMTH", Whole(0));
            Add("SLNG", Whole(0));
            Add("ATEX", Whole(1));
            Add("TEXC", Float(0));
            Add("ENDB", []);
        }

        Add("ENDB", []);
        return item.ToArray();
    }

    static byte[]? Read(Storage storage, string name)
    {
        if (!storage.TryOpenStream(name, out var s) || s == null)
        {
            return null;
        }

        using (s)
        {
            var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
    }

    static void Write(Storage storage, string name, byte[] data)
    {
        using var s = storage.OpenStream(name);
        s.Position = 0;
        s.SetLength(data.Length);
        s.Write(data);
    }

    static IEnumerable<(string Stream, byte[] Data)> Items(Storage game)
    {
        for (var i = 0; Read(game, "GameItem" + i) is { } d; i++)
        {
            yield return ("GameItem" + i, d);
        }
    }

    static int Count(byte[] gameData) => Records(gameData, 0).First(r => r.Tag == "SEDT").Data;

    // ---- The table's hash ----

    /// <summary>The hash the table file should carry in GameStg/MAC.</summary>
    public static byte[] HashOf(string vpx)
    {
        using var root = RootStorage.OpenRead(vpx);
        return Hash(root);
    }

    static void VerifyHash(string vpx)
    {
        using var root = RootStorage.OpenRead(vpx);
        var game = root.OpenStorage("GameStg");
        if (
            Read(game, "Version") is not { } version
            || BitConverter.ToInt32(version) < 1000 // older files hash their items too
            || Read(game, "MAC") is not { } stored
            || !stored.AsSpan().SequenceEqual(Hash(root))
        )
        {
            throw new InvalidDataException("this table file can't be changed safely");
        }
    }

    static void Rehash(string vpx)
    {
        using var root = RootStorage.Open(vpx, FileMode.Open, FileAccess.ReadWrite);
        Write(root.OpenStorage("GameStg"), "MAC", Hash(root));
        root.Flush();
    }

    /// <summary>VPX's table hash (pintable.cpp): MD2 over the settings, leaving out the items, images and sounds.</summary>
    static byte[] Hash(RootStorage root)
    {
        var input = new MemoryStream();
        var game = root.OpenStorage("GameStg");
        root.TryOpenStorage("TableInfo", out var info); // a table may have none
        void Info(string name)
        {
            if (info != null && Read(info, name) is { } bytes)
            {
                input.Write(bytes);
            }
        }
        void Tagged(byte[] d)
        {
            // Each record's tag and data, without its length.
            foreach (var r in Records(d, 0))
            {
                input.Write(d, r.Start + 4, 4);
                input.Write(d, r.Data, r.End - r.Data);
            }
        }

        input.Write("Visual Pinball"u8);
        input.Write(Read(game, "Version")!);
        foreach (
            var name in new[]
            {
                "TableName",
                "AuthorName",
                "TableVersion",
                "ReleaseDate",
                "AuthorEmail",
                "AuthorWebSite",
                "TableBlurb",
                "TableDescription",
                "TableRules",
            }
        )
        {
            Info(name);
        }

        if (Read(game, "CustomInfoTags") is { } tags)
        {
            Tagged(tags);
            foreach (var r in Records(tags, 0).Where(r => r.Tag == "CUST"))
            {
                Info(Encoding.UTF8.GetString(tags, r.Data + 4, BitConverter.ToInt32(tags, r.Data)));
            }
        }

        Tagged(Read(game, "GameData")!);
        for (var i = 0; Read(game, "Collection" + i) is { } collection; i++)
        {
            Tagged(collection);
        }

        return Md2(input.ToArray());
    }

    // RFC 1319; .NET has no MD2.
    static readonly byte[] Pi = Convert.FromHexString(
        "292E43C9A2D87C013D3654A1ECF0061362A705F3C0C7738C98932BD9BC4C82CA1E9B573CFDD4E01667426F188A17E512"
            + "BE4EC4D6DA9EDE49A0FBF58EBB2FEE7AA968799115B2073F94C210890B225F21807F5D9A5A903227353ECCE7BFF79703"
            + "FF1930B348A5B5D1D75E922AAC56AAC64FB838D296A47DB676FC6BE29C7404F1459D705964718720865BCF65E62DA802"
            + "1B6025ADAEB0B9F61C46616934407E0F5547A323DD51AF3AC35CF9CEBAC5EA262C530D6E85288409D3DFCDF441814D52"
            + "6ADC37C86CC1ABFA24E17B080CBDB14A7888958BE363E86DE9CBD5FE3B001D39F2EFB70E6658D0E4A67772F8EB754B0A"
            + "314450B48FED1F1ADB998D339F118314"
    );

    public static byte[] Md2(byte[] message)
    {
        var pad = 16 - message.Length % 16;
        var m = new byte[message.Length + pad + 16];
        message.CopyTo(m, 0);
        m.AsSpan(message.Length, pad).Fill((byte)pad);
        var checksum = m.AsSpan(message.Length + pad);
        var last = 0;
        for (var i = 0; i < message.Length + pad; i += 16)
        {
            for (var j = 0; j < 16; j++)
            {
                last = checksum[j] ^= Pi[m[i + j] ^ last];
            }
        }

        var x = new byte[48];
        for (var i = 0; i < m.Length; i += 16)
        {
            for (var j = 0; j < 16; j++)
            {
                x[16 + j] = m[i + j];
                x[32 + j] = (byte)(x[16 + j] ^ x[j]);
            }

            var t = 0;
            for (var j = 0; j < 18; j++)
            {
                for (var k = 0; k < 48; k++)
                {
                    t = x[k] ^= Pi[t];
                }

                t = (t + j) % 256;
            }
        }

        return x[..16];
    }
}
