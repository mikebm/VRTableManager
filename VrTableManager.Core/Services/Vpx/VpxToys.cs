using System.Numerics;
using System.Text.RegularExpressions;
using static VrTableManager.Services.VpxFile;

namespace VrTableManager.Services;

/// <summary>
/// A table's own toys (ramps, plastics, toys and the rest standing on its playfield, as 3D primitives), ready to draw
/// over the lobby's playfield video (see <see cref="VpxCabinet.Toys"/>). Parts are in playfield space, metres: x across
/// from the playfield's centre (right), y up from its surface, z along it from its centre (towards the player), the
/// playfield lying flat. The lobby tips and scales them onto whichever cabinet's playfield shows the table.
/// </summary>
public sealed class VpxToyModel
{
    public List<VpxCabinetPart> Parts { get; init; } = [];

    /// <summary>The table's playfield, metres: x across, y along.</summary>
    public Vector2 PlayfieldSize { get; init; }

    /// <summary>Vertices in the toys found, whether kept or not (over the budget, <see cref="Parts"/> is empty).</summary>
    public int Vertices { get; init; }
    public bool OverBudget { get; init; }

    /// <summary>Primitives taken as toys.</summary>
    public int Primitives { get; init; }
}

public static partial class VpxCabinet
{
    /// <summary>Lightest top a toy may have above the playfield (VPX units, ≈ 5 mm): flatter parts are in the video already.</summary>
    const float ToyMinTop = 0.005f / VpuToMetres;

    // The playfield itself (VPW's "BM_Playfield", a desktop "Playfield_Mesh"), the parts that are the cabinet, the
    // room or light rather than something standing on the playfield, a flipper's raised pose (VPW's "BM_LeftFlipperUp",
    // Fish Tales's "BM_FlipperLUp", shown by the script in place of the resting one) and an option's other look
    // ("BM_RampCoversAlt"). Words, not letters inside one: each starts the name, follows "_" or a digit, or starts a
    // capitalised word ("BallShadow"), so "Mushroom", "Hourglass" and "Cobalt" stay toys.
    // VLM names its baked meshes "Gate01_BM_Dark_Room": the table's dark-room bake of a part, not a part of the room.
    static readonly Regex VlmBake = new(@"_BM_(?:Dark|Lit)_Room\d*$", RegexOptions.IgnoreCase);

    // VLM bakes a part dark and lights it with additive lightmaps: "Gate01_BM_Dark_Room" alone is nearly black (Iron Man),
    // so the general-illumination lightmap "Gate01_LM_GI" is kept with it, drawn adding its light (the lobby, by the
    // lightmap material). The flasher, insert and room lightmaps are the table's lamps, left out.
    static readonly Regex GiLightmap = new(@"_LM_GI$", RegexOptions.IgnoreCase);

    static readonly Regex NotToy = new(
        @"(?:^|(?<=[^A-Za-z])|(?<=[a-z])(?=[A-Z]))(?i:playfield|pincab|cabinet|cab(?-i:(?![a-z]))|blade|siderail|side_?rail|lockdown|lockbar|backbox|backglass|room|floor|ceiling|glass|reflect|shadow|vr_)"
            + @"|(?i:flipper[lr]?\d*up)$|(?:_(?i:alt)|Alt)\d*$"
    );

    /// <summary>
    /// How much to brighten a table's baked toys, from the brightness (linear) of the texels they use. VPW bakes are
    /// lit in VPX by lightmaps the lobby doesn't draw, so some come out very dark (Ghostbusters LE). They're lifted
    /// until their lightest parts reach <see cref="BakePeak"/>, at most <see cref="MaxBakeGain"/> times. A table with
    /// bright parts already (Fish Tales) is left as it is.
    /// </summary>
    public static float BakeGain(List<float> brightness)
    {
        if (brightness.Count == 0)
        {
            return 1;
        }
        brightness.Sort();
        var peak = brightness[(int)(0.98f * (brightness.Count - 1))];
        return Math.Clamp(BakePeak / MathF.Max(peak, 1e-4f), 1, MaxBakeGain);
    }

    const float BakePeak = 0.4f,
        MaxBakeGain = 5;

    // The lowest a second deck's own parts reach (VPX units, 7 cm): ordinary plastics and ramps sit well under it.
    const float DeckBottom = 150;

    // VPW's flasher domes: stored white, and coloured by the script at start ("InitFlasher 1, "red"").
    static readonly Regex InitFlasher = new(
        @"(?:^|:)\s*InitFlasher\s+(\d+)\s*,\s*""([a-z]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Multiline
    );

    /// <summary>
    /// Gives each dome base ("Flasherbase1", picture "dome2basewhite") the colour the script sets, and drops its lit
    /// copy ("Flasherlit1"), which the table shows only while it flashes. The Avengers's two red domes drew grey.
    /// </summary>
    static void ColourFlashers(List<Prim> toys, string vpxPath)
    {
        string script;
        try
        {
            script = WithoutComments(RomAudio.Script(vpxPath));
        }
        catch
        {
            return; // no script to read: the domes stay as the file has them
        }
        foreach (Match m in InitFlasher.Matches(script))
        {
            var n = m.Groups[1].Value;
            var colour = m.Groups[2].Value.ToLowerInvariant();
            foreach (var p in toys)
            {
                if (
                    p.Name.Equals("Flasherbase" + n, StringComparison.OrdinalIgnoreCase)
                    && p.Image != null
                    && p.Image.EndsWith("basewhite", StringComparison.OrdinalIgnoreCase)
                )
                {
                    p.Image = p.Image[..^"white".Length] + colour;
                }
            }
            toys.RemoveAll(p =>
                p.Name.Equals("Flasherlit" + n, StringComparison.OrdinalIgnoreCase)
            );
        }
    }

    /// <summary>
    /// The table's toys: its visible 3D primitives with a picture or a material, standing on the playfield (up to 45 cm
    /// above it, within its outline), not cabinet parts (<see cref="Load"/>'s or <see cref="LooksLikeCabinetPart"/>-named
    /// ones on the playfield's edge), not the VR room, not VLM lightmaps ("LM_"), not the playfield's own mesh or anything
    /// else lying flat on it, and not the thin wall parts the lobby copies onto the default cabinet's walls. VPX ramps, walls and
    /// rubbers (built from curves) are left out: tables built from those (most older ones) have few toys this way.
    /// Over <paramref name="maxVertices"/> in all, no parts come back, only the count. Null when the table can't be read.
    /// </summary>
    public static VpxToyModel? Toys(string vpxPath, int maxVertices)
    {
        try
        {
            var t = Read(vpxPath, meshes: true);
            float w = t.Right - t.Left,
                h = t.Bottom - t.Top;
            if (w <= 0 || h <= 0)
            {
                return null;
            }

            ShowScriptShown(t, vpxPath);
            DropVrHidden(t, vpxPath);
            var picked = Pick(t);
            const float cm = 1f / 100f / VpuToMetres;
            // Lit and unlit copies of a part, "…gioff" and "…gion" (Tales of the Arabian Nights's ramp, plastics, screws
            // and walls): the file shows the unlit one and the script swaps in the lit one, or hides both until it
            // starts. Drawn once, lit, as the video shows the table: dropping the unlit copy and skipping the hidden lit
            // one left that table's back half bare.
            var byName = t
                .Prims.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var litOf = new Dictionary<Prim, Prim>();
            foreach (var p in t.Prims.Where(p => OffVariant.IsMatch(p.Name)))
            {
                var i = p.Name.LastIndexOf("off", StringComparison.OrdinalIgnoreCase);
                if (
                    i >= 0
                    && byName.TryGetValue(p.Name[..i] + "on" + p.Name[(i + 3)..], out var lit)
                    && lit != p
                )
                {
                    litOf[p] = lit;
                }
            }
            var unlitOf = litOf
                .GroupBy(kv => kv.Value)
                .ToDictionary(g => g.Key, g => g.First().Key);
            // Of the edge parts the lobby may copy onto the default cabinet's walls, only the walls themselves: all
            // but a few of their vertices in the outer bands, each band's no more than 4 cm deep. The rest (Medieval
            // Madness's wire ramps, Attack from Mars's chrome rails and clear ramps, Elvira's screws) only reach the
            // edge: the lobby leaves them off its walls, piece by piece, so they belong here. Skipping them all left
            // most tables' ramps and metal shown nowhere.
            var edge = EdgePrims(t, picked).ToHashSet();
            var skip = picked.ToHashSet();
            // VPX walls count only as metal rails and picture-covered plastics: a clear or rubber wall (Rocky's tall
            // "lrail") is a guard or a bumper the cabinet and the playfield already show.
            bool ToyWall(Prim p) =>
                p.Material != null
                && t.Materials.TryGetValue(p.Material, out var wm)
                && !p.Material.Contains("rubber", StringComparison.OrdinalIgnoreCase)
                && (wm.IsMetal || !string.IsNullOrWhiteSpace(p.Image) && !wm.OpacityActive)
                && Bounds(p, t).Item2.Z <= 150;
            var toys = t
                .Prims.Concat(t.Walls.Where(ToyWall))
                .Where(p =>
                    !unlitOf.ContainsKey(p) // a lit copy: comes in through its unlit one
                    && (p.Visible || litOf.ContainsKey(p))
                )
                .Select(p => litOf.GetValueOrDefault(p) ?? p)
                .Where(p =>
                    !skip.Contains(p)
                    && !(
                        (edge.Contains(p) || unlitOf.TryGetValue(p, out var u) && edge.Contains(u))
                        && IsWallOnly(p, t)
                    )
                    && p.Use3DMesh
                    && p.Verts != null
                    && p.Indices != null
                    && p.NumVerts > 0
                    // A picture, or at least a material: metal rails, wire guides and brackets usually have only a
                    // metal material, and are drawn in its colour.
                    && (
                        !string.IsNullOrWhiteSpace(p.Image)
                        || !string.IsNullOrWhiteSpace(p.Material) && !IsPicturelessClear(p, t)
                    )
                    && (!NotGeometry.IsMatch(p.Name) || GiLightmap.IsMatch(p.Name))
                    && !NotToy.IsMatch(GiLightmap.Replace(VlmBake.Replace(p.Name, ""), ""))
                    && !(IsGlassMaterial(p, t) && IsPlayfieldWide(p, t))
                    && SpaceOf(p.Group, t) == 0
                )
                .Where(p =>
                {
                    var (a, b) = Bounds(p, t);
                    if (
                        b.Z < ToyMinTop
                        || b.Z > 45 * cm
                        || a.Z < -15 * cm
                        || a.X < t.Left - w * 0.05f
                        || b.X > t.Right + w * 0.05f
                        || a.Y < t.Top - h * 0.08f
                        || b.Y > t.Bottom + h * 0.05f
                    )
                    {
                        return false;
                    }
                    // Thousands of vertices on a few millimetres: Batman 66's posts are 25,000 each, 1.6 cm across, and
                    // thirty of them came to 750,000. A detailed figure is a few hundred to a cm² of floor.
                    var footprint =
                        MathF.Max(b.X - a.X, 0.5f * cm) * MathF.Max(b.Y - a.Y, 0.5f * cm);
                    if (p.NumVerts > 5_000 && p.NumVerts / (footprint / (cm * cm)) > 10_000)
                    {
                        return false;
                    }
                    // Playfield-sized and nearly flat: a second playfield (an insert or lighting layer), not a toy.
                    return !(b.X - a.X >= w * 0.8f && b.Y - a.Y >= h * 0.8f && b.Z < 1 * cm);
                })
                .ToList();
            // A second playfield raised over the first (Banzai Run's, which the real machine stands in its backbox):
            // what's on it floated high above the table.
            var decks = t
                .Prims.Concat(t.Walls)
                .Where(p =>
                    p.Visible
                    && string.IsNullOrWhiteSpace(p.Image)
                    && !NotGeometry.IsMatch(p.Name)
                    && !LooksLikeCabinetPart(p.Name)
                )
                .Select(p => Bounds(p, t))
                .Where(d =>
                    d.Item1.Z >= DeckBottom
                    && d.Item1.Z <= 400
                    && d.Item2.X - d.Item1.X >= w * 0.7f
                    && d.Item2.Y - d.Item1.Y >= h * 0.4f
                    && d.Item2.Z - d.Item1.Z <= 120
                    && d.Item1.X >= t.Left - w * 0.1f
                    && d.Item2.X <= t.Right + w * 0.1f
                )
                .ToList();
            bool OnDeck(Vector3 a, Vector3 b) =>
                decks.Any(d =>
                {
                    var c = (a + b) / 2;
                    return a.Z >= d.Item1.Z - 15
                        && c.X >= d.Item1.X
                        && c.X <= d.Item2.X
                        && c.Y >= d.Item1.Y
                        && c.Y <= d.Item2.Y;
                });
            toys.RemoveAll(p =>
            {
                var (a, b) = Bounds(p, t);
                return OnDeck(a, b);
            });
            toys = DropPoses(toys, t);
            // A lit copy beside the unlit one (24's "Safehouse_on" over "Safehouse"): the script shows one at a time.
            var names = toys.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // And an unlit copy beside the lit one (The Addams Family's "RGP9_GI1_5off" over "RGP9_GI1_5"): the video
            // shows the table lit.
            toys = toys.Where(p =>
                    !(
                        p.Name.EndsWith("_on", StringComparison.OrdinalIgnoreCase)
                        && names.Contains(p.Name[..^3])
                    )
                    && !(
                        p.Name.EndsWith("off", StringComparison.OrdinalIgnoreCase)
                        && names.Contains(p.Name[..^3].TrimEnd('_'))
                    )
                )
                .ToList();

            DropUnreadableLightmaps(toys, vpxPath);
            // Over budget: the lightmaps go first, biggest first, keeping every baked mesh (dark, but there).
            var total = toys.Sum(p => p.NumVerts);
            foreach (
                var lm in toys.Where(p => GiLightmap.IsMatch(p.Name))
                    .OrderByDescending(p => p.NumVerts)
                    .ToList()
            )
            {
                if (total <= maxVertices)
                {
                    break;
                }
                total -= lm.NumVerts;
                toys.Remove(lm);
            }
            // A lightmap without the baked mesh it lights is a stray.
            var bakes = toys.Where(p => VlmBake.IsMatch(p.Name))
                .Select(p => VlmBake.Replace(p.Name, ""))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            toys.RemoveAll(p =>
                GiLightmap.IsMatch(p.Name) && !bakes.Contains(GiLightmap.Replace(p.Name, ""))
            );
            // A bake whose lightmap was dropped for the budget (Iron Man's 729,000-vertex "Parts") would be near black:
            // mark it, and the lobby lifts it.
            var lightened = toys.Where(p => GiLightmap.IsMatch(p.Name))
                .Select(p => GiLightmap.Replace(p.Name, ""))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (
                var p in toys.Where(p =>
                    VlmBake.IsMatch(p.Name) && !lightened.Contains(VlmBake.Replace(p.Name, ""))
                )
            )
            {
                p.SelfLit = 0.3f;
            }
            ColourFlashers(toys, vpxPath);

            var vertices = toys.Sum(p => p.NumVerts);
            var size = new Vector2(w * VpuToMetres, h * VpuToMetres);
            if (vertices > maxVertices)
            {
                return new VpxToyModel
                {
                    PlayfieldSize = size,
                    Vertices = vertices,
                    Primitives = toys.Count,
                    OverBudget = true,
                };
            }

            float cx = (t.Left + t.Right) / 2,
                cy = (t.Top + t.Bottom) / 2;
            var parts = new List<VpxCabinetPart>();
            foreach (var p in toys)
            {
                var m = FullMatrix(p, t);
                var normalMatrix = Matrix4x4.Invert(m, out var inv) ? Matrix4x4.Transpose(inv) : m;
                var n = p.NumVerts;
                var pos = new float[n * 3];
                var nrm = new float[n * 3];
                var uv = new float[n * 2];
                var world = new Vector3[n];
                for (var i = 0; i < n; i++)
                {
                    var o = i * 8;
                    var v = Vector3.Transform(
                        new Vector3(p.Verts![o], p.Verts[o + 1], p.Verts[o + 2]),
                        m
                    );
                    world[i] = v;
                    var nn = Vector3.TransformNormal(
                        new Vector3(p.Verts[o + 3], p.Verts[o + 4], p.Verts[o + 5]),
                        normalMatrix
                    );
                    // Up where a normal is missing or broken: Die Hard Trilogy's "BM_BIPL" has infinite ones, and Godot
                    // warned (with a backtrace) for each of thousands of them, holding the lobby for over a second.
                    nn =
                        nn.LengthSquared() is var len && float.IsFinite(len) && len > 1e-12f
                            ? Vector3.Normalize(nn)
                            : Vector3.UnitZ;
                    // VPX (x right, y towards the player, z up) → playfield space (x right, y up, z towards the player),
                    // the same swap as Load, so VPX's index order gives Godot's front faces as it does there.
                    pos[i * 3] = (v.X - cx) * VpuToMetres;
                    pos[i * 3 + 1] = v.Z * VpuToMetres;
                    pos[i * 3 + 2] = (v.Y - cy) * VpuToMetres;
                    nrm[i * 3] = nn.X;
                    nrm[i * 3 + 1] = nn.Z;
                    nrm[i * 3 + 2] = nn.Y;
                    uv[i * 2] = p.Verts[o + 6];
                    uv[i * 2 + 1] = p.Verts[o + 7];
                }
                parts.Add(
                    new VpxCabinetPart
                    {
                        Name = p.Name,
                        Positions = pos,
                        Normals = nrm,
                        Uvs = uv,
                        Indices = WithoutSideWalls(
                            skip.Any(s => s.Name == p.Name + "_BackBoard")
                                ? WithoutBackBoard(p.Indices!, world, t)
                                : (int[])p.Indices!.Clone(),
                            world,
                            t
                        ),
                        Image = p.Image,
                        Material = MaterialOrDefault(p.Material, t),
                        SelfLit = Math.Clamp(p.SelfLit, 0f, 1f),
                    }
                );
            }
            // VPX's own ramps (Avengers's wire ramps, Foo Fighters's rails): drawn from their drag points as the height map
            // does, flat ribbons for wires. A flat ramp with a picture is drawn with it: many are cut-outs of characters
            // and scenery (Deadpool's Wolverine, Ghostbusters Slimer's city), which without it were grey slabs.
            foreach (var r in t.Ramps)
            {
                if (
                    HeightMapSkip.IsMatch(r.Name)
                    || NotToy.IsMatch(r.Name)
                    || SpaceOf(r.Group, t) != 0
                    || r.Material == null
                    || !t.Materials.TryGetValue(r.Material, out var rampMat)
                )
                {
                    continue;
                }
                var pictured = r.Type == 0 && r.Image != null ? new List<(Vector3 P, Vector2 Uv)>() : null;
                var plain = RampTriangles(r, v => v, 1f, true, pictured, new Vector2(w, h));
                var tris = plain.Concat(pictured?.Select(v => v.P) ?? []).ToList();
                if (
                    tris.Count == 0
                    || vertices + tris.Count > maxVertices
                    || OnDeck(tris.Aggregate(Vector3.Min), tris.Aggregate(Vector3.Max))
                )
                {
                    continue;
                }
                var top = tris.Max(v => v.Z);
                if (top < ToyMinTop || top > 15 * (1f / 100f / VpuToMetres)) // taller is a guard, not a ramp (Rocky's 21 cm "lrail")
                {
                    continue;
                }
                vertices += tris.Count;
                if (plain.Count > 0)
                {
                    parts.Add(RampPart(r.Name, plain, null, null, rampMat));
                }
                if (pictured is { Count: > 0 })
                {
                    // VPX uses a ramp picture's see-through parts whatever the material says, so the lobby is told to.
                    var mat = rampMat with
                    {
                        Name = rampMat.Name + " (ramp)",
                        Opacity = rampMat.OpacityActive ? rampMat.Opacity : 1,
                        OpacityActive = true,
                    };
                    parts.Add(
                        RampPart(
                            r.Name,
                            pictured.Select(v => v.P).ToList(),
                            pictured.Select(v => v.Uv).ToList(),
                            r.Image,
                            mat
                        )
                    );
                }

                VpxCabinetPart RampPart(
                    string name,
                    List<Vector3> corners,
                    List<Vector2>? uvs,
                    string? image,
                    VpxMaterial material
                )
                {
                    var pos = new float[corners.Count * 3];
                    var nrm = new float[corners.Count * 3];
                    var uv = new float[corners.Count * 2];
                    for (var i = 0; i < corners.Count; i++)
                    {
                        pos[i * 3] = (corners[i].X - cx) * VpuToMetres;
                        pos[i * 3 + 1] = corners[i].Z * VpuToMetres;
                        pos[i * 3 + 2] = (corners[i].Y - cy) * VpuToMetres;
                        if (uvs != null)
                        {
                            uv[i * 2] = uvs[i].X;
                            uv[i * 2 + 1] = uvs[i].Y;
                        }
                    }
                    for (var i = 0; i + 2 < corners.Count; i += 3)
                    {
                        var n = Vector3.Cross(
                            corners[i + 1] - corners[i],
                            corners[i + 2] - corners[i]
                        );
                        // Up, in lobby space (VPX z): ribbons are seen from above.
                        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
                        if (n.Z < 0)
                        {
                            n = -n;
                        }
                        for (var k = 0; k < 3; k++)
                        {
                            nrm[(i + k) * 3] = n.X;
                            nrm[(i + k) * 3 + 1] = n.Z;
                            nrm[(i + k) * 3 + 2] = n.Y;
                        }
                    }
                    return new VpxCabinetPart
                    {
                        Name = name,
                        Positions = pos,
                        Normals = nrm,
                        Uvs = uv,
                        Indices = Enumerable.Range(0, corners.Count).ToArray(),
                        Image = image,
                        Material = material,
                    };
                }
            }
            // The tops of the table's walls: the plastics its lights, domes and posts stand on.
            foreach (var wall in t.Tops)
            {
                if (
                    NotToy.IsMatch(wall.Name)
                    || SpaceOf(wall.Group, t) != 0
                    || wall.Height < ToyMinTop
                    || wall.Height > 15 * (1f / 100f / VpuToMetres)
                    || wall.Image == null && wall.Material == null
                )
                {
                    continue;
                }
                var a = new Vector3(wall.Outline.Aggregate(Vector2.Min), wall.Height);
                var b = new Vector3(wall.Outline.Aggregate(Vector2.Max), wall.Height);
                // Table-wide and picture-less is glass or a cover; past the table's edges, the room's.
                if (
                    OnDeck(a, b)
                    || a.X < t.Left - w * 0.05f
                    || b.X > t.Right + w * 0.05f
                    || a.Y < t.Top - h * 0.08f
                    || b.Y > t.Bottom + h * 0.05f
                    || wall.Image == null && b.X - a.X >= w * 0.7f && b.Y - a.Y >= h * 0.7f
                )
                {
                    continue;
                }
                var tris = Triangulate(wall.Outline);
                var count = wall.Outline.Count;
                if (tris.Count == 0 || vertices + count > maxVertices)
                {
                    continue;
                }
                var pos = new float[count * 3];
                var nrm = new float[count * 3];
                var uv = new float[count * 2];
                for (var i = 0; i < count; i++)
                {
                    var v = wall.Outline[i];
                    pos[i * 3] = (v.X - cx) * VpuToMetres;
                    // A hair apart from each other: overlapping plastics at one height flickered.
                    pos[i * 3 + 1] = (wall.Height + parts.Count % 8 * 0.2f) * VpuToMetres;
                    pos[i * 3 + 2] = (v.Y - cy) * VpuToMetres;
                    nrm[i * 3 + 1] = 1;
                    // VPX lays a top's picture over the whole table.
                    uv[i * 2] = (v.X - t.Left) / w;
                    uv[i * 2 + 1] = (v.Y - t.Top) / h;
                }
                vertices += count;
                parts.Add(
                    new VpxCabinetPart
                    {
                        Name = wall.Name,
                        Positions = pos,
                        Normals = nrm,
                        Uvs = uv,
                        Indices = tris.ToArray(),
                        Image = wall.Image,
                        Material = MaterialOrDefault(wall.Material, t),
                    }
                );
            }
            return new VpxToyModel
            {
                Parts = parts,
                PlayfieldSize = size,
                Vertices = vertices,
                Primitives = toys.Count,
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The part's material, or for a name the table has no material for (Dark Princess keeps 11 of them: its "Peg"
    /// and "Metal" parts name others) a plain grey one, as VPX still draws those with its default.
    /// </summary>
    static VpxMaterial? MaterialOrDefault(string? name, TableData t) =>
        string.IsNullOrWhiteSpace(name) ? null
        : t.Materials.TryGetValue(name, out var m) ? m
        : new VpxMaterial(
            name,
            0xB0B0B0,
            name.Contains("metal", StringComparison.OrdinalIgnoreCase),
            0.5f,
            1f,
            false
        );

    /// <summary>Spans most of the playfield both ways: the playfield glass under another name, not a plastic or ramp that happens to be glass-coloured.</summary>
    static bool IsPlayfieldWide(Prim p, TableData t)
    {
        var (a, b) = Bounds(p, t);
        return b.X - a.X >= (t.Right - t.Left) * 0.7f && b.Y - a.Y >= (t.Bottom - t.Top) * 0.7f;
    }

    /// <summary>
    /// A baked mesh's triangles less the back board the cabinet took out of it (<see cref="BakedBackBoard"/>, Fish
    /// Tales's "BM_Parts_BackBoard"), by the same test: upright, facing along the playfield, in the band at its back.
    /// Left in, the board was drawn twice. <paramref name="world"/>: the mesh's vertices in VPX playfield space.
    /// </summary>
    static int[] WithoutBackBoard(int[] indices, Vector3[] world, TableData t)
    {
        bool InBand(Vector3 v) =>
            v.Y >= t.Top - 60
            && v.Y <= t.Top + 40
            && v.Z is >= -10 and <= 500
            && v.X >= t.Left - 60
            && v.X <= t.Right + 60;
        var kept = new List<int>(indices.Length);
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            Vector3 a = world[indices[i]],
                b = world[indices[i + 1]],
                c = world[indices[i + 2]];
            var n = Vector3.Cross(b - a, c - a);
            var board =
                InBand(a)
                && InBand(b)
                && InBand(c)
                && n.LengthSquared() >= 1e-6f
                && MathF.Abs(Vector3.Normalize(n).Y) >= 0.7f;
            if (!board)
            {
                kept.Add(indices[i]);
                kept.Add(indices[i + 1]);
                kept.Add(indices[i + 2]);
            }
        }
        return kept.ToArray();
    }

    /// <summary>
    /// Takes out lightmaps whose picture the lobby can't read (OpenEXR without VPX's FreeImage): they drew as a grey
    /// haze. Their bakes count as having none, and are brightened.
    /// </summary>
    static void DropUnreadableLightmaps(List<Prim> toys, string vpxPath)
    {
        if (ExrPicture.CanRead || !toys.Any(p => GiLightmap.IsMatch(p.Name)))
        {
            return;
        }
        var images = VpxImages.ListImages(vpxPath);
        var unreadable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Unreadable(string name)
        {
            if (!unreadable.TryGetValue(name, out var bad))
            {
                var info = images.FirstOrDefault(i =>
                    string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)
                );
                var bytes = info == null ? null : VpxImages.ExtractImage(vpxPath, info.Index);
                bad = bytes != null && ExrPicture.IsExr(bytes);
                unreadable[name] = bad;
            }
            return bad;
        }
        toys.RemoveAll(p => GiLightmap.IsMatch(p.Name) && p.Image != null && Unreadable(p.Image));
    }

    /// <summary>
    /// Takes out the lightmaps whose picture didn't read after all (a damaged or one-channel OpenEXR, too little memory
    /// for it): without it they drew as a grey haze. Their bakes are marked to be brightened, as ones without a lightmap
    /// are.
    /// </summary>
    public static void DropLightmaps(VpxToyModel model, Func<string, bool> readFailed)
    {
        var dark = model
            .Parts.Where(p =>
                GiLightmap.IsMatch(p.Name) && (p.Image == null || readFailed(p.Image))
            )
            .ToList();
        foreach (var lightmap in dark)
        {
            model.Parts.Remove(lightmap);
            var name = GiLightmap.Replace(lightmap.Name, "");
            foreach (var bake in model.Parts)
            {
                if (
                    VlmBake.IsMatch(bake.Name)
                    && VlmBake
                        .Replace(bake.Name, "")
                        .Equals(name, StringComparison.OrdinalIgnoreCase)
                )
                {
                    bake.SelfLit = 0.3f;
                }
            }
        }
    }

    /// <summary>
    /// A baked mesh's side walls cut out: faces flat on the playfield's left or right edge (within 4 mm), facing
    /// across. Such a face goes if it reaches 5 cm up and runs a tenth of the playfield's length (a ramp's or a figure's
    /// faces at the edge are shorter). It also goes if it's part of the wall's tall back end, which comes in small pieces:
    /// joined faces that start within 2 cm of the table's back, reach 15 cm, and stay in its back fifth. The cabinet draws its side walls, and these showed through them as dark wedges and spikes (Iron Man's
    /// "Parts_BM_Dark_Room").
    /// </summary>
    static int[] WithoutSideWalls(int[] indices, Vector3[] world, TableData t)
    {
        const float cm = 1f / 100f / VpuToMetres;
        var length = (t.Bottom - t.Top) * 0.1f;
        bool AtSide(Vector3 v) => v.X <= t.Left + 0.4f * cm || v.X >= t.Right - 0.4f * cm;
        var flat = new List<int>(); // where each such face starts in indices
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            Vector3 a = world[indices[i]],
                b = world[indices[i + 1]],
                c = world[indices[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (AtSide(a) && AtSide(b) && AtSide(c) && MathF.Abs(normal.X) > 0.8f * normal.Length())
            {
                flat.Add(i);
            }
        }
        if (flat.Count == 0)
        {
            return indices;
        }

        // Faces sharing a corner (to half a millimetre: a bake splits vertices) are one piece.
        var piece = Enumerable.Range(0, flat.Count).ToArray();
        int Find(int f)
        {
            while (piece[f] != f)
            {
                f = piece[f] = piece[piece[f]];
            }
            return f;
        }
        var corners = new Dictionary<(int, int, int), int>();
        for (var f = 0; f < flat.Count; f++)
        {
            for (var k = 0; k < 3; k++)
            {
                var v = world[indices[flat[f] + k]] / (0.05f * cm);
                var at = ((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
                if (corners.TryGetValue(at, out var other))
                {
                    piece[Find(f)] = Find(other);
                }
                else
                {
                    corners[at] = f;
                }
            }
        }

        var backEnd = t.Top + (t.Bottom - t.Top) / 5;
        float Highest(int i) =>
            MathF.Max(
                world[indices[i]].Z,
                MathF.Max(world[indices[i + 1]].Z, world[indices[i + 2]].Z)
            );
        bool AtBack(int i) =>
            world[indices[i]].Y <= backEnd
            && world[indices[i + 1]].Y <= backEnd
            && world[indices[i + 2]].Y <= backEnd;

        var tall = new HashSet<int>(); // pieces reaching 15 cm in the back fifth
        var fromBack = new HashSet<int>(); // pieces starting at the table's back
        for (var f = 0; f < flat.Count; f++)
        {
            var i = flat[f];
            if (!AtBack(i))
            {
                continue;
            }
            if (Highest(i) >= 15 * cm)
            {
                tall.Add(Find(f));
            }
            if (Enumerable.Range(i, 3).Any(k => world[indices[k]].Y <= t.Top + 2 * cm))
            {
                fromBack.Add(Find(f));
            }
        }
        tall.IntersectWith(fromBack);

        var cut = new HashSet<int>();
        for (var f = 0; f < flat.Count; f++)
        {
            var i = flat[f];
            Vector3 a = world[indices[i]],
                b = world[indices[i + 1]],
                c = world[indices[i + 2]];
            var wall =
                Highest(i) >= 5 * cm
                && MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - MathF.Min(a.Y, MathF.Min(b.Y, c.Y))
                    >= length;
            if (wall || AtBack(i) && tall.Contains(Find(f)))
            {
                cut.Add(i);
            }
        }
        if (cut.Count == 0)
        {
            return indices;
        }

        var kept = new List<int>(indices.Length);
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            if (!cut.Contains(i))
            {
                kept.AddRange([indices[i], indices[i + 1], indices[i + 2]]);
            }
        }
        return [.. kept];
    }

    /// <summary>
    /// <summary>
    /// True when a part is only wall the lobby keeps on the default cabinet (RealCabinet.OwnWallsOn), by its numbers:
    /// at least 90% of its vertices in the playfield's outer eighth either side or its back eighth; a side's no more
    /// than 3 cm deep across, at least 2 cm high and along at least 70% of the playfield; the back's at least 10 cm
    /// high, across at least a fifth of the playfield, and no deeper along it than 8 cm or 15% of its height (a board
    /// leaning back, or a sign on it; the lobby measures where most of its area is, finer than this). Tales of
    /// the Arabian Nights's "sidewallsgion" (both side walls in one mesh) and X-Men's Sentinel board are walls; a wire
    /// ramp down a side (Medieval Madness's catapult ramp, 8 cm across), Batman 66's 3 cm metal walls along half the
    /// sides and The Getaway's low guide wall at the back are not, and stay toys: the lobby would leave them off its
    /// walls too, and skipped here they'd show nowhere.
    /// </summary>
    static bool IsWallOnly(Prim p, TableData t)
    {
        if (p.Verts == null || p.NumVerts == 0)
        {
            return false;
        }

        const float cm = 1f / 100f / VpuToMetres;
        float w = t.Right - t.Left,
            h = t.Bottom - t.Top;
        var m = FullMatrix(p, t);
        // Per band (left, right, back): its vertices' extent in x, y and z.
        var lo = new Vector3[3];
        var hi = new Vector3[3];
        var any = new bool[3];
        // Each side's reach along the playfield (x) and highest point (y), back corners included: a flat wall of a few
        // big triangles has vertices only at its ends (White Water's side walls), so without them it had no length,
        // and a tapered one looked too low.
        var along = new Vector2[2];
        var top = new float[2];
        Array.Fill(along, new Vector2(float.MaxValue, float.MinValue));
        var inner = 0;
        for (var i = 0; i < p.NumVerts; i++)
        {
            var o = i * 8;
            var v = Vector3.Transform(new Vector3(p.Verts[o], p.Verts[o + 1], p.Verts[o + 2]), m);
            bool left = v.X <= t.Left + w / 8,
                right = v.X >= t.Right - w / 8,
                back = v.Y <= t.Top + h / 8;
            if (left || right)
            {
                ref var reach = ref along[left ? 0 : 1];
                reach = new(MathF.Min(reach.X, v.Y), MathF.Max(reach.Y, v.Y));
                top[left ? 0 : 1] = MathF.Max(top[left ? 0 : 1], v.Z);
            }
            // The back corners are both: they count as wall but measure neither, or a side wall's back end made it
            // look 14 cm deep along, and a back board's ends as deep across.
            var band =
                back && !left && !right ? 2
                : left && !back ? 0
                : right && !back ? 1
                : -1;
            if (band >= 0)
            {
                lo[band] = any[band] ? Vector3.Min(lo[band], v) : v;
                hi[band] = any[band] ? Vector3.Max(hi[band], v) : v;
                any[band] = true;
            }
            else if (!back && !left && !right)
            {
                inner++;
            }
        }

        if (inner > p.NumVerts * 0.1f || !any.Any(a => a))
        {
            return false;
        }

        for (var s = 0; s < 2; s++)
        {
            if (
                any[s]
                && (
                    hi[s].X - lo[s].X > 3 * cm
                    || top[s] - MathF.Max(lo[s].Z, 0) < 2 * cm
                    || along[s].Y - along[s].X < h * 0.7f
                )
            )
            {
                return false;
            }
        }

        var height = hi[2].Z - MathF.Max(lo[2].Z, 0);
        return !any[2]
            || height >= 10 * cm
                && hi[2].X - lo[2].X >= w * 0.2f
                && hi[2].Y - lo[2].Y <= MathF.Max(8 * cm, height * 0.15f);
    }

    static readonly Regex NumberedName = new(@"^(?<stem>.*?)(?<n>\d+)$");

    /// <summary>
    /// A toy's animation frames: parts named alike but for a number at the end ("BM_LeftSling1" to "BM_LeftSling4"),
    /// with the same picture, in the same place (within 1 cm). The script shows one at a time; drawn together they
    /// flicker through each other. The lowest-numbered is kept.
    /// </summary>
    static List<Prim> DropPoses(List<Prim> toys, TableData t)
    {
        const float cm = 1f / 100f / VpuToMetres;
        var kept = new List<(Prim P, string? Stem, Vector3 A, Vector3 B)>();
        // Lowest number first, whatever the file order: "Sling1" is the resting one, not "Sling3".
        foreach (
            var p in toys.OrderBy(p =>
                NumberedName.Match(p.Name) is { Success: true } m
                && int.TryParse(m.Groups["n"].Value, out var n)
                    ? n
                    : 0
            )
        )
        {
            var stem = NumberedName.Match(p.Name) is { Success: true } m
                ? m.Groups["stem"].Value
                : null;
            var (a, b) = Bounds(p, t);
            if (
                stem != null
                && kept.Any(k =>
                    string.Equals(k.Stem, stem, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(k.P.Image, p.Image, StringComparison.OrdinalIgnoreCase)
                    && Vector3.Distance(k.A, a) < cm
                    && Vector3.Distance(k.B, b) < cm
                )
            )
            {
                continue;
            }

            kept.Add((p, stem, a, b));
        }
        return kept.Select(k => k.P).ToList();
    }
}
