using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class LocalTableTests : SmokeBase
{
    [Fact]
    public void RemixReadsInstalledTables()
    {
        RequireTables("RemixReadsInstalledTables");
        var testTablesRoot = Smoke.TestTablesRoot;

        // VPU Remix check on real tables: every selected table must read as a VPX, or a remix made from it would be refused
        // as "wrong version" (decal fonts and drag points are written outside the usual records).
        {
            var real =
                testTablesRoot != null
                    ? Directory
                        .GetFiles(testTablesRoot, "*.vpx", SearchOption.AllDirectories)
                        .OrderBy(f => new FileInfo(f).Length)
                        .Take(12)
                        .ToList()
                    : [];
            if (real.Count == 0)
            {
                Assert.Skip(
                    testTablesRoot == null
                        ? "remix: local table check (set VRTM_TEST_TABLES_DIR to run it)"
                        : "remix: no VPX tables in VRTM_TEST_TABLES_DIR"
                );
            }
            else
            {
                var bad = real.Where(f => !VpuRemix.LooksLikeVpx(f))
                    .Select(Path.GetFileName)
                    .ToList();
                Check(
                    bad.Count == 0,
                    $"remix: installed tables read as VPX ({real.Count} checked{(bad.Count > 0 ? "; not: " + string.Join(", ", bad) : "")})"
                );
            }
        }
    }

    [Fact]
    public void AfmCabinetParts()
    {
        RequireTables("AfmCabinetParts");

        WithTable(
            "AC-DC Premium VR Room",
            "AC/DC's cabinet: outer panels (one front panel, not its near copy), the side art its script sets, and the backboard (a VPX wall)",
            vpx =>
                PartsOf(vpx) is { } named
                && named.ContainsKey("TAFCabLeft")
                && named.ContainsKey("TAFCabRight")
                && named.ContainsKey("TAFCabFront") != named.ContainsKey("TAFCabFront1")
                && named.GetValueOrDefault("LeftCab")?.Image == "sidecabL"
                && named.GetValueOrDefault("BackboardWallOff")
                    is { Image: "backboard", VertexCount: 16 }
        );
        SkipIfNoTables("AfmCabinetParts");
    }

    [Fact]
    public void AfmOrAcDcCabinet()
    {
        RequireTables("AfmOrAcDcCabinet");

        WithTable(
            "Attack from Mars (Bally 1995) g5k",
            "AFM's cabinet: its rear wall, and one coin-door key (not both copies the script swaps between)",
            vpx =>
                PartsOf(vpx) is { } named
                && named.ContainsKey("REARWALL")
                && named.ContainsKey("VR_Key") != named.ContainsKey("VR_KeyShake")
        );
        SkipIfNoTables("AfmOrAcDcCabinet");
    }

    [Fact]
    public void VpwBackBoards()
    {
        RequireTables("VpwBackBoards");

        foreach (
            var vpw in new[] { "Fish Tales (Williams 1992) VPW", "Metallica Premium Monsters" }
        )
        {
            WithTable(
                vpw,
                $"{vpw}: the back board, taken out of the VPW baked mesh",
                vpx => PartsOf(vpx) is { } named && named.ContainsKey("BM_Parts_BackBoard")
            );
        }
        SkipIfNoTables("VpwBackBoards");
    }

    [Fact]
    public void ToysAndBoardsA()
    {
        RequireTables("ToysAndBoardsA");

        // The lobby's optional 3D toys (VpxCabinet.Toys): the baked toys, not the playfield, the lightmaps, the back board the
        // cabinet already has, a flipper's raised pose or a slingshot's other frames; and over the budget, nothing but the count.
        WithTable(
            "Fish Tales (Williams 1992) VPW",
            "Fish Tales's toys: the boat, reel and ramps, one pose each, in playfield space",
            vpx =>
                VpxCabinet.Toys(vpx, int.MaxValue) is { OverBudget: false } toys
                && toys.Parts.Select(p => p.Name).ToHashSet() is var names
                && names.IsSupersetOf([
                    "BM_Parts",
                    "BM_Reel",
                    "BM_MetalRamps",
                    "BM_FlipperLDown",
                    "BM_LeftSling1",
                ])
                && !names.Overlaps([
                    "BM_Playfield",
                    "BM_FlipperLUp",
                    "BM_LeftSling2",
                    "BM_RampCoversAlt",
                    "BM_Parts_BackBoard",
                ])
                && !names.Any(n => n.StartsWith("LM_", StringComparison.OrdinalIgnoreCase))
                // Centred on the playfield and standing on it: x within half its width, nothing much below it.
                && toys.Parts.All(p =>
                    Enumerable
                        .Range(0, p.VertexCount)
                        .All(i =>
                            Math.Abs(p.Positions[i * 3]) < toys.PlayfieldSize.X * 0.6f
                            && p.Positions[i * 3 + 1] > -0.16f
                        )
                )
                && VpxCabinet.Toys(vpx, 1000) is { OverBudget: true, Parts.Count: 0 } over
                && over.Vertices == toys.Vertices
        );
        SkipIfNoTables("ToysAndBoardsA");
    }

    [Fact]
    public void ToysAndBoardsB()
    {
        RequireTables("ToysAndBoardsB");

        WithTable(
            "JAWS 50Th Anniversary",
            "JAWS: rail screws left out; its back art (Wall15, 2.7 cm up in VPX) stretched down to the playfield, the black board behind it gone",
            vpx =>
                VpxCabinet.Load(vpx) is { } model
                && model.Parts.All(p => p.VertexCount <= 30_000)
                && !model.Parts.Any(p =>
                    p.Name.StartsWith("RightRailscrew", StringComparison.OrdinalIgnoreCase)
                )
                && !model.Parts.Any(p => p.Name == "Wall007")
                && model.Parts.FirstOrDefault(p => p.Name == "Wall15") is { } art
                && model.PlayfieldCorners is [var back, ..]
                // The art's foot, where the back of the playfield is: within a few millimetres of the playfield.
                && Enumerable.Range(0, art.VertexCount).Min(i => art.Positions[i * 3 + 1]) - back.Y
                    is > -0.01f
                        and < 0.006f
        );
        SkipIfNoTables("ToysAndBoardsB");
    }

    [Fact]
    public void LowSideBoards()
    {
        RequireTables("LowSideBoards");

        // The low wooden boards on the playfield's edges (about an inch tall): without them the playfield picture's dark
        // edge showed as a gap round the playfield.
        foreach (
            var (table, boards) in new[]
            {
                ("JAWS 50Th Anniversary", new[] { "Wall98", "Wall64" }),
                ("AC-DC Premium VR Room", new[] { "sidewood" }),
                ("Medieval Madness (Williams 1997)_DarthVito", new[] { "Wall271", "Wall272" }),
                ("Attack from Mars (Bally 1995) g5k", new[] { "WOODRAILS" }),
            }
        )
        {
            WithTable(
                table,
                $"{table}: the low side boards round the playfield ({string.Join(", ", boards)})",
                vpx => PartsOf(vpx) is { } named && boards.All(named.ContainsKey)
            );
        }
        SkipIfNoTables("LowSideBoards");
    }

    [Fact]
    public void ArtBoardsA()
    {
        RequireTables("ArtBoardsA");

        WithTable(
            "Elvira and the Party Monsters",
            "Elvira: its art board and what hangs on it, not the VR kit's dark board over it; the printed inner walls the script shows",
            vpx =>
                PartsOf(vpx) is { } named
                && named.ContainsKey("background")
                && !named.ContainsKey("Pincab_Backwall")
                && named.ContainsKey("MSWall")
                && named.ContainsKey("deadheadsframe")
                && named.ContainsKey("Cab_Black")
        );
        SkipIfNoTables("ArtBoardsA");
    }

    [Fact]
    public void ArtBoardsB()
    {
        RequireTables("ArtBoardsB");

        WithTable(
            "Dungeons and Dragons (Bally 1987)",
            "Dungeons & Dragons: its back picture standing 9% in from the back edge (\"Backdrop\")",
            vpx => PartsOf(vpx) is { } named && named.ContainsKey("Backdrop")
        );
        SkipIfNoTables("ArtBoardsB");
    }

    [Fact]
    public void WallPartsFaceOut()
    {
        RequireTables("WallPartsFaceOut");

        // Each part built from a VPX wall, on its own: nearly every triangle's front faces where its normals point (Godot's
        // front face is clockwise seen from in front, so (c−a)×(b−a) points out of it). A box wall is only 8 triangles,
        // too few to show in a count over a whole cabinet.
        foreach (
            var wallTable in new[]
            {
                "AC-DC Premium VR Room",
                "Monster Bash (Williams 1998)",
                "Mass Effect 1.7.2",
                "KISS (Stern 2015)",
                "JAWS 50Th Anniversary",
                "JohnWick",
            }
        )
        {
            WithTable(
                wallTable,
                $"{wallTable}: every wall part faces out (triangles along their normals)",
                vpx =>
                {
                    var wallNames = VpxCabinet
                        .ListWalls(vpx)
                        .Select(w => w.Name)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var walls =
                        VpxCabinet.Load(vpx)?.Parts.Where(p => wallNames.Contains(p.Name)).ToList()
                        ?? [];
                    if (walls.Count == 0)
                    {
                        return false; // each of these tables has at least one wall in its cabinet
                    }
                    foreach (var part in walls)
                    {
                        int agree = 0,
                            total = 0;
                        for (var k = 0; k + 2 < part.Indices.Length; k += 3)
                        {
                            System.Numerics.Vector3 P(int i) =>
                                new(
                                    part.Positions[i * 3],
                                    part.Positions[i * 3 + 1],
                                    part.Positions[i * 3 + 2]
                                );
                            System.Numerics.Vector3 N(int i) =>
                                new(
                                    part.Normals[i * 3],
                                    part.Normals[i * 3 + 1],
                                    part.Normals[i * 3 + 2]
                                );
                            int a = part.Indices[k],
                                b = part.Indices[k + 1],
                                c = part.Indices[k + 2];
                            var face = System.Numerics.Vector3.Cross(P(c) - P(a), P(b) - P(a));
                            if (face.LengthSquared() < 1e-14f)
                            {
                                continue;
                            }
                            total++;
                            if (System.Numerics.Vector3.Dot(face, N(a) + N(b) + N(c)) > 0)
                            {
                                agree++;
                            }
                        }
                        if (total == 0 || agree < total * 0.95)
                        {
                            Console.WriteLine(
                                $"   {part.Name}: {agree} of {total} triangles face along their normals"
                            );
                            return false;
                        }
                    }
                    return true;
                }
            );
        }
        SkipIfNoTables("WallPartsFaceOut");
    }

    [Fact]
    public void RealMedievalMadnessCabinet()
    {
        RequireTables("RealMedievalMadnessCabinet");

        var realCab = Installed("Medieval Madness");
        if (realCab != null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var model = VpxCabinet.Load(realCab);
            var size = model == null ? default : model.Max - model.Min;
            Console.WriteLine(
                $"this PC's Medieval Madness cabinet: {model?.Parts.Count} parts, {size.X:F2}x{size.Y:F2}x{size.Z:F2} m, {sw.ElapsedMilliseconds} ms"
            );
            Check(
                model != null
                    && size.X is > 0.6f and < 0.9f
                    && size.Y is > 1.7f and < 2.2f
                    && model.Parts.Any(p => p.Name == "PinCab_Backglass"),
                "a real VR table's cabinet comes out real-size (≈0.7 m wide, ≈1.9 m tall) with its backglass"
            );
            // Stands on all four legs: the lowest point in the front fifth and in the back fifth both on the floor.
            if (model != null)
            {
                float LowIn(float from, float to) =>
                    model
                        .Parts.SelectMany(p =>
                            Enumerable
                                .Range(0, p.Positions.Length / 3)
                                .Where(i =>
                                    p.Positions[i * 3 + 2] >= from && p.Positions[i * 3 + 2] <= to
                                )
                                .Select(i => p.Positions[i * 3 + 1])
                        )
                        .DefaultIfEmpty(9f)
                        .Min();
                var fifth = (model.Max.Z - model.Min.Z) / 5;
                float front = LowIn(model.Max.Z - fifth, model.Max.Z),
                    back = LowIn(model.Min.Z, model.Min.Z + fifth);
                Console.WriteLine(
                    $"   tipped {model.Tilt * 180 / MathF.PI:0.0}°: front low {front:0.000} m, back low {back:0.000} m, playfield slope {model.PlayfieldSlope * 180 / MathF.PI:0.0}°"
                );
                Check(
                    model.Tilt > 0 && front < 0.01f && back < 0.01f && model.PlayfieldSlope > 0.03f,
                    "a real VR cabinet is tipped to stand on its front and back legs, playfield sloping down to the player"
                );
            }
            // Godot's front face is clockwise as seen from in front, so (c−a)×(b−a) points out of it. On a real cabinet
            // nearly every triangle's front should face where its own normals point, or the lobby lights it inside out.
            int agree = 0,
                total = 0;
            foreach (var part in model?.Parts ?? [])
            {
                for (var k = 0; k + 2 < part.Indices.Length; k += 3)
                {
                    System.Numerics.Vector3 P(int i) =>
                        new(
                            part.Positions[i * 3],
                            part.Positions[i * 3 + 1],
                            part.Positions[i * 3 + 2]
                        );
                    System.Numerics.Vector3 N(int i) =>
                        new(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
                    int a = part.Indices[k],
                        b = part.Indices[k + 1],
                        c = part.Indices[k + 2];
                    var face = System.Numerics.Vector3.Cross(P(c) - P(a), P(b) - P(a));
                    if (face.LengthSquared() < 1e-14f)
                    {
                        continue;
                    }

                    total++;
                    if (System.Numerics.Vector3.Dot(face, N(a) + N(b) + N(c)) > 0)
                    {
                        agree++;
                    }
                }
            }

            Console.WriteLine($"   front faces along their normals: {agree} of {total} triangles");
            Check(
                total > 0 && agree > total * 0.9,
                $"a real cabinet's front faces point where its normals do ({agree * 100 / Math.Max(total, 1)}%)"
            );
        }
        else
        {
            Assert.Skip(
                "real Medieval Madness cabinet check (set VRTM_TEST_TABLES_DIR to run local table checks)"
            );
        }
    }

    [Fact]
    public void RealAttackFromMarsPlayfield()
    {
        RequireTables("RealAttackFromMarsPlayfield");

        var realAfm = Installed("Attack from Mars");
        if (realAfm != null)
        {
            var pf = VpxImages.ExtractPlayfield(realAfm);
            var pick = VpxImages.PickPlayfield(
                VpxImages.ListImages(realAfm),
                VpxImages.PlayfieldImageName(realAfm)
            );
            Console.WriteLine(
                $"this PC's Attack from Mars: playfield '{pick?.Name}' {pick?.Width}x{pick?.Height}, {pf?.Length / 1024} KB"
            );
            Check(
                pf != null && pick!.Height >= 2048 && pf[0] == 0x89,
                "a real table gives its full-resolution playfield (≥ 2048 px tall)"
            );
        }
        else
        {
            Assert.Skip(
                "real Attack from Mars playfield check (set VRTM_TEST_TABLES_DIR to run local table checks)"
            );
        }
    }
}
