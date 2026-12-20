using System.Numerics;
using System.Text.RegularExpressions;
using static VrTableManager.Services.VpxFile;

namespace VrTableManager.Services;

public static partial class VpxCabinet
{
    /// <summary>Tallest thing a height map records above the playfield (VPX units, ≈ 22 cm, about glass height): ramps, toys, back decorations.</summary>
    public const float HeightMapTop = 400f;

    /// <summary>
    /// How deep below its top the topmost thing at a spot is taken to reach, at most (VPX units, ≈ 1.6 cm). A ramp
    /// floor or a plastic is a few millimetres thick, so the playfield shows under it rather than a solid block
    /// running down to the playfield; a solid toy becomes a shell, dark underneath.
    /// </summary>
    public const float HeightMapLayer = 30f;

    /// <summary>
    /// The table's playfield seen from straight above: for each pixel, how high the topmost visible thing on the
    /// playfield is there (<see cref="PlayfieldHeightMap.Heights"/>) and where its underside is
    /// (<see cref="PlayfieldHeightMap.Undersides"/>), so ramps and plastics can be looked under. 0 = the playfield,
    /// 1 = <see cref="HeightMapTop"/>; rows run from the back of the playfield (top of the picture) to the front,
    /// like the lobby video. Built from the table's visible 3D primitives, which is how modern tables (VPW's baked
    /// "BM_" meshes) draw their ramps, plastics and toys, plus VPX's own ramps (wire ramps, flat ramps with walls);
    /// VPX walls are left out, so older tables built from walls come out mostly flat. Null when the table can't be read. <paramref name="include"/> picks primitives by name (diagnostics).
    /// </summary>
    public static PlayfieldHeightMap? HeightMap(
        string vpxPath,
        int width = 384,
        int height = 768,
        Func<string, bool>? include = null
    )
    {
        try
        {
            var t = Read(vpxPath, meshes: true);
            var pw = t.Right - t.Left;
            var ph = t.Bottom - t.Top;
            if (pw <= 0 || ph <= 0)
            {
                return null;
            }

            var meshes = new List<(Vector3[] Px, int[] Idx)>();
            foreach (var p in t.Prims)
            {
                if (
                    !p.Visible
                    || !p.Use3DMesh
                    || p.Verts == null
                    || p.Indices == null
                    || p.NumVerts == 0
                )
                {
                    continue;
                }

                if (
                    NotGeometry.IsMatch(p.Name)
                    || IsPlayfieldGlass(p.Name)
                    || HeightMapSkip.IsMatch(p.Name)
                )
                {
                    continue;
                }

                if (SpaceOf(p.Group, t) != 0)
                {
                    continue; // cabinet / room space
                }

                if (include != null && !include(p.Name))
                {
                    continue;
                }

                var m = FullMatrix(p, t);
                var px = new Vector3[p.NumVerts];
                for (var i = 0; i < p.NumVerts; i++)
                {
                    var v = Vector3.Transform(
                        new Vector3(p.Verts[i * 8], p.Verts[i * 8 + 1], p.Verts[i * 8 + 2]),
                        m
                    );
                    px[i] = new Vector3(
                        (v.X - t.Left) / pw * width,
                        (v.Y - t.Top) / ph * height,
                        v.Z
                    );
                }
                meshes.Add((px, p.Indices));
            }
            // VPX's own ramps (JAWS's wire ramps): many tables draw some of theirs this way rather than as primitives.
            foreach (var r in t.Ramps)
            {
                if (
                    HeightMapSkip.IsMatch(r.Name)
                    || SpaceOf(r.Group, t) != 0
                    || (include != null && !include(r.Name))
                )
                {
                    continue;
                }

                var tris = RampTriangles(
                    r,
                    v => new Vector2((v.X - t.Left) / pw * width, (v.Y - t.Top) / ph * height),
                    width / pw
                );
                if (tris.Count > 0)
                {
                    meshes.Add((tris.ToArray(), Enumerable.Range(0, tris.Count).ToArray()));
                }
            }
            // First the tops, then (knowing them) the undersides of whatever is on top.
            var top = new float[width * height];
            var used = 0;
            foreach (var (px, idx) in meshes)
            {
                var drew = false;
                for (var i = 0; i + 2 < idx.Length; i += 3)
                {
                    drew |= Raster(
                        top,
                        null,
                        width,
                        height,
                        px[idx[i]],
                        px[idx[i + 1]],
                        px[idx[i + 2]]
                    );
                }

                if (drew)
                {
                    used++;
                }
            }
            var under = (float[])top.Clone();
            foreach (var (px, idx) in meshes)
            {
                for (var i = 0; i + 2 < idx.Length; i += 3)
                {
                    Raster(top, under, width, height, px[idx[i]], px[idx[i + 1]], px[idx[i + 2]]);
                }
            }

            for (var i = 0; i < top.Length; i++)
            {
                top[i] = Math.Clamp(top[i] / HeightMapTop, 0f, 1f);
                under[i] = Math.Clamp(under[i] / HeightMapTop, 0f, top[i]);
            }
            return new PlayfieldHeightMap(
                width,
                height,
                top,
                under,
                used,
                new Vector2(pw * VpuToMetres, ph * VpuToMetres),
                HeightMapTop * VpuToMetres
            );
        }
        catch
        {
            return null;
        }
    }

    // Cabinet body, glass and the room never stand on the playfield; the apron does, and stays.
    static readonly Regex HeightMapSkip = new(
        @"pincab|cabinet|^cab|blade|siderail|side_?rail|lockdown|lockbar|backbox|backglass|room|floor|ceiling|glass|reflect|shadow",
        RegexOptions.IgnoreCase
    );

    /// <summary>
    /// Draws one triangle into the height map. With <paramref name="under"/> null it keeps the highest point per pixel
    /// in <paramref name="top"/>; otherwise it keeps in <paramref name="under"/> the lowest point that still belongs
    /// to the top layer (within <see cref="HeightMapLayer"/> of the top). True when it changed any pixel.
    /// </summary>
    static bool Raster(float[] top, float[]? under, int w, int h, Vector3 a, Vector3 b, Vector3 c)
    {
        // Entirely above what's recorded (a backbox, a topper): not playfield.
        if (a.Z > HeightMapTop * 1.5f && b.Z > HeightMapTop * 1.5f && c.Z > HeightMapTop * 1.5f)
        {
            return false;
        }

        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        if (minX > maxX || minY > maxY)
        {
            return false;
        }

        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        var any = false;

        bool Put(int i, float zHigh, float zLow)
        {
            if (under == null)
            {
                if (zHigh <= top[i])
                {
                    return false;
                }

                top[i] = zHigh;
                return true;
            }
            var layer = top[i] - HeightMapLayer;
            if (zHigh < layer)
            {
                return false;
            }

            var z = MathF.Max(zLow, layer);
            if (z >= under[i])
            {
                return false;
            }

            under[i] = z;
            return true;
        }

        if (MathF.Abs(area) < 1e-6f)
        {
            // Seen edge-on (a wall's side): it marks the pixels it passes over, from its top edge down.
            if (maxX - minX > 2 && maxY - minY > 2)
            {
                return false;
            }

            var zHigh = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            var zLow = MathF.Min(a.Z, MathF.Min(b.Z, c.Z));
            for (var y = minY; y <= maxY; y++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    any |= Put(y * w + x, zHigh, zLow);
                }
            }

            return any;
        }
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                float sx = x + 0.5f,
                    sy = y + 0.5f;
                var w0 = ((b.X - sx) * (c.Y - sy) - (b.Y - sy) * (c.X - sx)) / area;
                var w1 = ((c.X - sx) * (a.Y - sy) - (c.Y - sy) * (a.X - sx)) / area;
                var w2 = 1 - w0 - w1;
                if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f)
                {
                    continue;
                }

                var z = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                any |= Put(y * w + x, z, z);
            }
        }

        return any;
    }
}
