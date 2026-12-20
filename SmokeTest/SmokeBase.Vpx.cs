namespace SmokeTest;

// Builders for synthetic .vpx files (a few records of VPX's storage format), shared by the cabinet and image tests.
public abstract partial class SmokeBase
{
    protected static byte[] Rec(string tag, byte[] data) =>
        [
            .. BitConverter.GetBytes(4 + data.Length),
            .. System.Text.Encoding.ASCII.GetBytes(tag),
            .. data,
        ];

    protected static byte[] Str(string s) =>
        [.. BitConverter.GetBytes(s.Length), .. System.Text.Encoding.Latin1.GetBytes(s)];

    protected static byte[] I32(int v) => BitConverter.GetBytes(v);

    protected static byte[] ImageStream(string name, int w, int h, byte[] pic) =>
        [
            .. Rec("NAME", Str(name)),
            .. Rec("WDTH", I32(w)),
            .. Rec("HGHT", I32(h)),
            .. Rec("JPEG", []),
            .. Rec("NAME", Str(name)),
            .. Rec("SIZE", I32(pic.Length)),
            .. Rec("DATA", pic),
            .. Rec("ENDB", []),
            .. Rec("ENDB", []),
        ];

    protected static byte[] F32(params float[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();

    protected static byte[] WStr(string s) =>
        [.. BitConverter.GetBytes(s.Length), .. System.Text.Encoding.Unicode.GetBytes(s)];

    protected static byte[] Zip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (
            var z = new System.IO.Compression.ZLibStream(
                ms,
                System.IO.Compression.CompressionLevel.Optimal
            )
        )
        {
            z.Write(raw);
        }

        return ms.ToArray();
    }

    protected static byte[] Prim(
        string name,
        float[] verts8,
        ushort[] idx,
        bool compress,
        float[] pos,
        float[] size,
        float rotZ = 0,
        float traX = 0,
        string? mat = null,
        string? image = null
    )
    {
        var vb = F32(verts8);
        var ib = idx.SelectMany(BitConverter.GetBytes).ToArray();
        var recs = new List<byte>(BitConverter.GetBytes(19)); // item type: primitive
        recs.AddRange(Rec("VPOS", F32(pos[0], pos[1], pos[2], 0)));
        recs.AddRange(Rec("VSIZ", F32(size[0], size[1], size[2], 0)));
        recs.AddRange(Rec("RTV2", F32(rotZ)));
        recs.AddRange(Rec("RTV3", F32(traX)));
        recs.AddRange(Rec("NAME", WStr(name)));
        if (mat != null)
        {
            recs.AddRange(Rec("MATR", Str(mat)));
        }
        if (image != null)
        {
            recs.AddRange(Rec("IMAG", Str(image)));
        }

        recs.AddRange(Rec("U3DM", I32(1)));
        recs.AddRange(Rec("M3VN", I32(verts8.Length / 8)));
        if (compress)
        {
            var z = Zip(vb);
            recs.AddRange(Rec("M3CY", I32(z.Length)));
            recs.AddRange(Rec("M3CX", z));
        }
        else
        {
            recs.AddRange(Rec("M3DX", vb));
        }

        recs.AddRange(Rec("M3FN", I32(idx.Length)));
        if (compress)
        {
            var z = Zip(ib);
            recs.AddRange(Rec("M3CJ", I32(z.Length)));
            recs.AddRange(Rec("M3CI", z));
        }
        else
        {
            recs.AddRange(Rec("M3DI", ib));
        }

        recs.AddRange(Rec("ENDB", []));
        return [.. recs];
    }
}
