using System.Runtime.InteropServices;
using Godot;
using VrTableManager.Services;
using Parsed = VrLobby.RealCabinetLoader.Parsed;
using SurfaceData = VrLobby.RealCabinetLoader.SurfaceData;

namespace VrLobby;

/// <summary>
/// Tables' VR cabinets as read by <see cref="RealCabinetLoader"/>, kept on disk so the lobby (which restarts
/// after every game) doesn't re-read and re-compress them: merged surfaces, materials, DXT-compressed
/// mipmapped pictures and the placement, one file per table under %APPDATA%\VrTableManager\vr-lobby\cabinets.
/// A file holds the table's size and date; an updated table (or a newer <see cref="Version"/>) is read again
/// and overwrites it. Tables without a cabinet are remembered too. Reading and writing never throw.
/// The same layout, without the table stamp, is the lobby's bundled default cabinet (<see cref="TryLoadDump"/>).
/// </summary>
static class CabinetCache
{
    /// <summary>Bump when what Parse makes changes (texture size, merging, materials, which parts), so old files are re-read.</summary>
    const int Version = 25; // 25: table-sized parts with no picture dropped (Dark Princess's Primitive52); 24: hidden DMD decals dropped (24, Transformers: they covered the speakers), the VR backglass a script shows outside the VR collection kept (Dukes of Hazzard), playfield glass named by its material dropped (Walking Dead), group-prefixed VLM lightmaps dropped (Iron Man); 23: no lightmaps among the edge parts, a VR kit board kept where it reaches past the art; 22: back boards up to 10% in from the back edge, a flat upright picture among them (Dungeons & Dragons's Backdrop); 21: dropped back boards not taken back as edge parts; 20: a VR kit board over the table's art board dropped (Elvira's Pincab_Backwall); 19: flat parts mounted on the back board (Elvira's MSWall and dead heads); 18: parts the script always shows count as shown (Elvira's printed inner walls); 17: edge parts only on the playfield, not the VR room; 16: the table's playfield-edge parts kept too (edge: surfaces, for the default cabinet's walls); 15: back art starting just above the playfield stretched down to it (JAWS's Wall15); 14: see-through parts aren't taken as side boards (JAWS's clear guards); 13: the low wooden side boards on the playfield's edges (JAWS's Wall98, AC/DC's sidewood); 12: an untextured back board stays unless a textured one covers it (JAWS's black Wall007 under Wall15's art); 11: near-identical copies dropped (AC/DC's second front panel), back boards judged with the script's pictures and only against a board in the same place; 10: walls' outward faces, parts found by place capped and de-duplicated, hidden back boards dropped, script images only from plain assignments; 9: playfield at the table's own slope (SLOP/SLPX), not the legs'; 8: parts read by place and from VPX walls (back boards), VPW baked back boards, camel-case "Cab" parts (AC/DC's TAFCabLeft/Right/Front), pictures the script sets; 4: cabinets tipped forward to stand on all four legs, and the playfield slope; 5: the table's own playfield walls; 6: alpha read by RealCabinetLoader.AlphaOf; 7: VR cabinet collections

    /// <summary>
    /// Layout of the bundled default cabinet. Separate from <see cref="Version"/> so a change in which parts a
    /// table's cabinet keeps doesn't throw away the shipped file; bump only when the file layout changes.
    /// </summary>
    const int DumpVersion = 3; // 2: triangles in VPX order (front faces outward); 3: playfield slope stored
    static readonly byte[] Magic = "VTMCAB"u8.ToArray();
    static readonly byte[] DumpMagic = "VTMDEF"u8.ToArray();

    // Named in the shared library, so the manager finds the same files (it counts the tables not yet read).
    public static string DefaultDir => VrTableManager.Lobby.CabinetFiles.DefaultDir;

    public static string FileFor(string vpx, string dir) =>
        VrTableManager.Lobby.CabinetFiles.FileFor(vpx, dir);

    /// <summary>True if the cache holds this version of the table (reads only the file's header, not the cabinet).</summary>
    public static bool IsCurrent(string vpx, string dir)
    {
        try
        {
            var fi = new FileInfo(vpx);
            var file = FileFor(vpx, dir);
            if (!fi.Exists || !File.Exists(file))
            {
                return false;
            }

            using var r = new BinaryReader(File.OpenRead(file));
            return r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)
                && r.ReadInt32() == Version
                && r.ReadInt64() == fi.Length
                && r.ReadInt64() == fi.LastWriteTimeUtc.Ticks;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True if the cache knows this version of the table: its cabinet, or null when it has none.</summary>
    public static bool TryLoad(string vpx, string dir, out Parsed? parsed)
    {
        parsed = null;
        try
        {
            var fi = new FileInfo(vpx);
            var file = FileFor(vpx, dir);
            if (!fi.Exists || !File.Exists(file))
            {
                return false;
            }

            using var r = new BinaryReader(new BufferedStream(File.OpenRead(file), 1 << 16));
            if (
                !r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)
                || r.ReadInt32() != Version
                || r.ReadInt64() != fi.Length
                || r.ReadInt64() != fi.LastWriteTimeUtc.Ticks
            )
            {
                return false;
            }

            if (!r.ReadBoolean())
            {
                return true; // known: no VR cabinet in this table
            }

            parsed = ReadBody(r);
            return true;
        }
        catch
        {
            parsed = null;
            return false; // truncated or locked: read the table instead
        }
    }

    /// <summary>Keeps what was read from this version of the table (null: it has no VR cabinet).</summary>
    public static void Save(string vpx, string dir, Parsed? parsed)
    {
        var file = FileFor(vpx, dir);
        var tmp = file + "." + System.Environment.ProcessId + ".tmp";
        try
        {
            var fi = new FileInfo(vpx);
            if (!fi.Exists)
            {
                return;
            }

            Directory.CreateDirectory(dir);
            using (var w = new BinaryWriter(new BufferedStream(File.Create(tmp), 1 << 16)))
            {
                w.Write(Magic);
                w.Write(Version);
                w.Write(fi.Length);
                w.Write(fi.LastWriteTimeUtc.Ticks);
                w.Write(parsed != null);
                if (parsed != null)
                {
                    WriteBody(w, parsed);
                }
            }
            File.Move(tmp, file, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tmp);
            }
            catch { } // full disk or read-only folder: just no cache this time
        }
    }

    /// <summary>A cabinet on its own, not tied to a table file: the lobby's default cabinet (see RealCabinetLoader.LoadDefault).</summary>
    public static bool TryLoadDump(Stream stream, out Parsed? parsed)
    {
        parsed = null;
        try
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (
                !r.ReadBytes(DumpMagic.Length).AsSpan().SequenceEqual(DumpMagic)
                || r.ReadInt32() != DumpVersion
            )
            {
                return false;
            }

            parsed = ReadBody(r);
            return true;
        }
        catch
        {
            parsed = null;
            return false;
        }
    }

    public static bool SaveDump(Parsed parsed, string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            using var w = new BinaryWriter(new BufferedStream(File.Create(file), 1 << 16));
            w.Write(DumpMagic);
            w.Write(DumpVersion);
            WriteBody(w, parsed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static Parsed ReadBody(BinaryReader r)
    {
        var centre = ReadVector3(r);
        var size = new Vector2(r.ReadSingle(), r.ReadSingle());
        var slope = r.ReadSingle();
        var bounds = new Aabb(ReadVector3(r), ReadVector3(r));
        Aabb? backbox = r.ReadBoolean() ? new Aabb(ReadVector3(r), ReadVector3(r)) : null;

        var images = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        var alpha = new Dictionary<string, Image.AlphaMode>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            var name = r.ReadString();
            alpha[name] = (Image.AlphaMode)r.ReadInt32();
            int w = r.ReadInt32(),
                h = r.ReadInt32();
            var mips = r.ReadBoolean();
            var format = (Image.Format)r.ReadInt32();
            images[name] = Image.CreateFromData(w, h, mips, format, r.ReadBytes(r.ReadInt32()));
        }

        var surfaces = new List<SurfaceData>();
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            var name = r.ReadString();
            var image = r.ReadBoolean() ? r.ReadString() : null;
            var material = r.ReadBoolean()
                ? new VpxMaterial(
                    r.ReadString(),
                    r.ReadUInt32(),
                    r.ReadBoolean(),
                    r.ReadSingle(),
                    r.ReadSingle(),
                    r.ReadBoolean()
                )
                : null;
            var lit = r.ReadSingle();
            var bg = r.ReadBoolean();
            surfaces.Add(
                new SurfaceData(
                    name,
                    ReadArray<Vector3>(r),
                    ReadArray<Vector3>(r),
                    ReadArray<Vector2>(r),
                    ReadArray<int>(r),
                    image,
                    material,
                    lit,
                    bg
                )
            );
        }

        return new Parsed
        {
            Surfaces = surfaces,
            Images = images,
            Alpha = alpha,
            PlayfieldCentre = centre,
            PlayfieldSize = size,
            PlayfieldSlope = slope,
            Bounds = bounds,
            Backbox = backbox,
        };
    }

    internal static void WriteBody(BinaryWriter w, Parsed parsed)
    {
        WriteVector3(w, parsed.PlayfieldCentre);
        w.Write(parsed.PlayfieldSize.X);
        w.Write(parsed.PlayfieldSize.Y);
        w.Write(parsed.PlayfieldSlope);
        WriteVector3(w, parsed.Bounds.Position);
        WriteVector3(w, parsed.Bounds.Size);
        w.Write(parsed.Backbox.HasValue);
        if (parsed.Backbox is { } box)
        {
            WriteVector3(w, box.Position);
            WriteVector3(w, box.Size);
        }

        w.Write(parsed.Images.Count);
        foreach (var (name, img) in parsed.Images)
        {
            w.Write(name);
            w.Write((int)parsed.Alpha.GetValueOrDefault(name));
            w.Write(img.GetWidth());
            w.Write(img.GetHeight());
            w.Write(img.HasMipmaps());
            w.Write((int)img.GetFormat());
            var data = img.GetData();
            w.Write(data.Length);
            w.Write(data);
        }

        w.Write(parsed.Surfaces.Count);
        foreach (var s in parsed.Surfaces)
        {
            w.Write(s.Name);
            w.Write(s.Image != null);
            if (s.Image != null)
            {
                w.Write(s.Image);
            }

            w.Write(s.Material != null);
            if (s.Material is { } m)
            {
                w.Write(m.Name);
                w.Write(m.BaseColour);
                w.Write(m.IsMetal);
                w.Write(m.Roughness);
                w.Write(m.Opacity);
                w.Write(m.OpacityActive);
            }
            w.Write(s.Lit);
            w.Write(s.Backglass);
            WriteArray<Vector3>(w, s.Verts);
            WriteArray<Vector3>(w, s.Norms);
            WriteArray<Vector2>(w, s.Uvs);
            WriteArray<int>(w, s.Indices);
        }
    }

    static Vector3 ReadVector3(BinaryReader r) =>
        new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    static void WriteVector3(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    /// <summary>Plain structs (vectors, ints) as one block of bytes.</summary>
    static T[] ReadArray<T>(BinaryReader r)
        where T : unmanaged
    {
        var items = new T[r.ReadInt32()];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(items.AsSpan()));
        return items;
    }

    static void WriteArray<T>(BinaryWriter w, T[] items)
        where T : unmanaged
    {
        w.Write(items.Length);
        w.Write(MemoryMarshal.AsBytes(items.AsSpan()));
    }
}
