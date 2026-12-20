using System.Numerics;

namespace VrTableManager.Services;

/// <summary>A material from the table (VPX "basic" or "metal").</summary>
public sealed record VpxMaterial(
    string Name,
    uint BaseColour,
    bool IsMetal,
    float Roughness,
    float Opacity,
    bool OpacityActive
)
{
    /// <summary>VPX COLORREF is 0x00BBGGRR.</summary>
    public (float R, float G, float B) Rgb =>
        (
            (BaseColour & 0xFF) / 255f,
            ((BaseColour >> 8) & 0xFF) / 255f,
            ((BaseColour >> 16) & 0xFF) / 255f
        );
}

/// <summary>
/// One cabinet part as a ready-to-draw triangle mesh in lobby space: metres, x right, y up, +z towards
/// the player, triangles wound so their front faces (Godot's) are the side the normals point to.
/// </summary>
public sealed class VpxCabinetPart
{
    public string Name { get; init; } = "";
    public float[] Positions { get; init; } = []; // x,y,z per vertex
    public float[] Normals { get; init; } = [];
    public float[] Uvs { get; init; } = []; // u,v per vertex
    public int[] Indices { get; init; } = [];
    public string? Image { get; init; }
    public VpxMaterial? Material { get; init; }

    /// <summary>VPX "disable lighting" (0..1): how much the part lights itself (backglasses, lit art) regardless of the room.</summary>
    public float SelfLit { get; set; }
    public int VertexCount => Positions.Length / 3;
}

/// <summary>A table's own 3D cabinet, in lobby space (floor at y = 0, centred on x = 0, front at z = <see cref="FrontZ"/>).</summary>
public sealed class VpxCabinetModel
{
    public List<VpxCabinetPart> Parts { get; init; } = [];

    /// <summary>Playfield corners in lobby space: back-left, back-right, front-right, front-left.</summary>
    public Vector3[] PlayfieldCorners { get; init; } = [];

    /// <summary>How far the cabinet was tipped forward to stand level on its legs (radians; see VpxCabinet.LevelingTilt).</summary>
    public float Tilt { get; init; }

    /// <summary>The playfield's slope, back end up (radians): the table's own slope, as VPX shows it (the legs' <see cref="Tilt"/> when the table names none).</summary>
    public float PlayfieldSlope =>
        PlayfieldCorners.Length == 4
            ? MathF.Atan2(
                PlayfieldCorners[0].Y - PlayfieldCorners[3].Y,
                PlayfieldCorners[3].Z - PlayfieldCorners[0].Z
            )
            : 0;
    public float FrontZ { get; init; }
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }

    /// <summary>Height of the playfield surface at its front edge (for the lockbar-height sanity check).</summary>
    public float PlayfieldFrontHeight => PlayfieldCorners.Length == 4 ? PlayfieldCorners[3].Y : 0;

    /// <summary>
    /// The table's own parts standing along its playfield's sides and back (visible, textured, not cabinet parts): the
    /// inner walls and back board a desktop table draws there (Elvira's "left_rail", "Right_rail", "background"). Same
    /// space as <see cref="Parts"/>; not part of the cabinet (its bounds and levelling ignore them). The lobby looks
    /// at them for a table's wall art (RealCabinet.OwnWallsOn).
    /// </summary>
    public List<VpxCabinetPart> EdgeParts { get; init; } = [];

    public IEnumerable<string> ImageNames =>
        Parts
            .Concat(EdgeParts)
            .Select(p => p.Image)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A playfield's heights seen from above (see <see cref="VpxCabinet.HeightMap"/>): <see cref="Heights"/> row by row from the
/// back, 0 = playfield surface, 1 = <see cref="TopMetres"/> above it.
/// </summary>
public sealed record PlayfieldHeightMap(
    int Width,
    int Height,
    float[] Heights,
    float[] Undersides,
    int Primitives,
    Vector2 SizeMetres,
    float TopMetres
)
{
    /// <summary>Share of the playfield with something standing on it (0..1); near 0 for tables built from walls and ramps.</summary>
    public float Coverage => Heights.Count(h => h > 0.02f) / (float)Heights.Length;
}

/// <summary>A primitive as read from the table, before any filtering (also used for diagnostics).</summary>
public sealed record VpxPrimitiveInfo(
    string Name,
    bool Visible,
    bool Use3DMesh,
    int Vertices,
    string? Image,
    string? Material,
    string? Group,
    Vector3 Min,
    Vector3 Max
);
