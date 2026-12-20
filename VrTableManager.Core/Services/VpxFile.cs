using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace VrTableManager.Services;

/// <summary>
/// Reading a .vpx file at the byte level: BIFF records ([int32 length][4-char tag][data]), the string and number
/// fields inside them, zlib blocks and whole-stream reads. What the records mean is up to the callers.
/// </summary>
internal static class VpxFile
{
    internal static byte[] Inflate(byte[] data, int expected)
    {
        using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        var outBuf = new byte[expected];
        var read = 0;
        while (read < expected)
        {
            var n = z.Read(outBuf, read, expected - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }
        return read == expected ? outBuf : outBuf[..read];
    }

    /// <summary>[int32 length][4-char tag][length-4 bytes] records from <paramref name="start"/> up to and including the first ENDB.</summary>
    internal static IEnumerable<(string Tag, byte[] Data)> Records(byte[] buf, int start)
    {
        foreach (var record in Fields(buf, start))
        {
            yield return record;
            if (record.Tag == "ENDB")
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// The same records without stopping at ENDB, for parts whose points each end with one. Stops at the end or at
    /// anything that doesn't parse.
    /// </summary>
    internal static IEnumerable<(string Tag, byte[] Data)> Fields(byte[] buf, int start)
    {
        var pos = start;
        while (pos + 8 <= buf.Length)
        {
            var len = BitConverter.ToInt32(buf, pos);
            if (len < 4 || len > buf.Length - pos - 4) // written so a huge length can't overflow
            {
                yield break;
            }

            var tag = Encoding.ASCII.GetString(buf, pos + 4, 4);
            var data = new byte[len - 4];
            Buffer.BlockCopy(buf, pos + 8, data, 0, data.Length);
            yield return (tag, data);
            pos += 4 + len;
        }
    }

    internal static float F(byte[] d) => d.Length >= 4 ? BitConverter.ToSingle(d, 0) : 0;

    internal static int I(byte[] d) => d.Length >= 4 ? BitConverter.ToInt32(d, 0) : 0;

    internal static Vector3 V3(byte[] d) =>
        d.Length >= 12
            ? new Vector3(
                BitConverter.ToSingle(d, 0),
                BitConverter.ToSingle(d, 4),
                BitConverter.ToSingle(d, 8)
            )
            : Vector3.Zero;

    internal static string? Str(byte[] d)
    {
        if (d.Length < 4)
        {
            return null;
        }

        var n = BitConverter.ToInt32(d, 0);
        return n < 0 || 4 + n > d.Length ? null : Encoding.Latin1.GetString(d, 4, n).TrimEnd('\0');
    }

    internal static string? WStr(byte[] d)
    {
        if (d.Length < 4)
        {
            return null;
        }

        var n = BitConverter.ToInt32(d, 0);
        // Wide strings store their length in bytes in older files and in characters in newer ones; accept both.
        if (n >= 0 && 4 + n * 2 <= d.Length)
        {
            return Encoding.Unicode.GetString(d, 4, n * 2).TrimEnd('\0');
        }

        if (n >= 0 && 4 + n <= d.Length)
        {
            return Encoding.Unicode.GetString(d, 4, n & ~1).TrimEnd('\0');
        }

        return null;
    }

    /// <summary>The stream's bytes, at most <paramref name="max"/> of them.</summary>
    internal static byte[] ReadAll(Stream s, int max = int.MaxValue)
    {
        var length = (int)Math.Min(s.Length, max);
        var buf = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = s.Read(buf, read, length - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }
        return read == length ? buf : buf[..read];
    }
}
