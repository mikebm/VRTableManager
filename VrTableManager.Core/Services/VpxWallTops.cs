using System.Numerics;
using System.Text;

namespace VrTableManager.Services;

public static partial class VpxCabinet
{
    /// <summary>
    /// The visible top of a VPX wall: most of a table's plastics, which its lights and posts stand on. The walls
    /// <see cref="ReadWall"/> builds are only the sides, so these are read apart, for the toys.
    /// </summary>
    sealed class WallTop
    {
        public string Name = "";
        public string? Image,
            Material,
            Group;
        public float Height = 50;

        /// <summary>The outline in table units, its smooth points already curved.</summary>
        public List<Vector2> Outline = [];
    }

    /// <summary>A wall's top (Surface::LoadData's tags), or null when it isn't drawn or has no area.</summary>
    static WallTop? ReadWallTop(byte[] buf)
    {
        var top = new WallTop();
        var visible = true;
        var pts = new List<(Vector2 P, bool Smooth)>();
        var inPoint = false;
        var pos = 4;
        while (pos + 8 <= buf.Length)
        {
            var len = BitConverter.ToInt32(buf, pos);
            if (len < 4 || len > buf.Length - pos - 4)
            {
                break;
            }

            var tag = Encoding.ASCII.GetString(buf, pos + 4, 4);
            var d = buf.AsSpan(pos + 8, len - 4).ToArray();
            pos += 4 + len;
            if (tag == "DPNT")
            {
                pts.Add((Vector2.Zero, false));
                inPoint = true;
                continue;
            }
            if (inPoint)
            {
                var (p, smooth) = pts[^1];
                switch (tag)
                {
                    case "VCEN" when d.Length >= 8:
                        p = new Vector2(BitConverter.ToSingle(d, 0), BitConverter.ToSingle(d, 4));
                        break;
                    case "SMTH":
                        smooth = I(d) != 0;
                        break;
                    case "ENDB":
                        inPoint = false;
                        break;
                }
                pts[^1] = (p, smooth);
                continue;
            }
            switch (tag)
            {
                case "NAME":
                    top.Name = WStr(d) ?? "";
                    break;
                case "IMAG":
                    top.Image = string.IsNullOrWhiteSpace(Str(d)) ? null : Str(d);
                    break;
                case "TOMA":
                    top.Material = string.IsNullOrWhiteSpace(Str(d)) ? null : Str(d);
                    break;
                case "GRUP":
                    top.Group = string.IsNullOrWhiteSpace(Str(d)) ? null : Str(d);
                    break;
                case "HTTP":
                    top.Height = F(d);
                    break;
                case "VSBL":
                    visible = I(d) != 0;
                    break;
            }
        }
        if (!visible || pts.Count < 3)
        {
            return null;
        }

        // Catmull-Rom through the smooth points, as the ramps are drawn; straight between sharp ones.
        var n = pts.Count;
        for (var i = 0; i < n; i++)
        {
            var (p1, s1) = pts[i];
            var (p2, s2) = pts[(i + 1) % n];
            var p0 = s1 ? pts[(i + n - 1) % n].P : 2 * p1 - p2;
            var p3 = s2 ? pts[(i + 2) % n].P : 2 * p2 - p1;
            var steps = s1 || s2 ? 8 : 1;
            for (var k = 0; k < steps; k++)
            {
                var t = k / (float)steps;
                var p =
                    0.5f
                    * (
                        2 * p1
                        + (p2 - p0) * t
                        + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                        + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t
                    );
                if (top.Outline.Count == 0 || Vector2.DistanceSquared(top.Outline[^1], p) > 0.01f)
                {
                    top.Outline.Add(p);
                }
            }
        }
        return top.Outline.Count < 3 ? null : top;
    }

    /// <summary>Cuts a simple outline (either way round, concave too) into triangles: indices into it, by ear clipping.</summary>
    static List<int> Triangulate(IReadOnlyList<Vector2> outline)
    {
        static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        var area = 0f;
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            area += a.X * b.Y - b.X * a.Y;
        }
        var left = Enumerable.Range(0, outline.Count).ToList();
        if (area < 0)
        {
            left.Reverse();
        }

        var tris = new List<int>();
        while (left.Count >= 3)
        {
            var clipped = false;
            for (var i = 0; i < left.Count && !clipped; i++)
            {
                int ia = left[(i + left.Count - 1) % left.Count],
                    ib = left[i],
                    ic = left[(i + 1) % left.Count];
                var (a, b, c) = (outline[ia], outline[ib], outline[ic]);
                if (
                    Cross(a, b, c) <= 0
                    || left.Any(j =>
                        j != ia
                        && j != ib
                        && j != ic
                        && Cross(a, b, outline[j]) >= 0
                        && Cross(b, c, outline[j]) >= 0
                        && Cross(c, a, outline[j]) >= 0
                    )
                )
                {
                    continue;
                }
                tris.AddRange([ia, ib, ic]);
                left.RemoveAt(i);
                clipped = true;
            }
            if (!clipped)
            {
                break; // an outline that crosses itself: what's cut so far
            }
        }
        return tris;
    }
}
