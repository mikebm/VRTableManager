using System.Security.Cryptography;
using System.Text;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.Lobby;

/// <summary>
/// Where the VR lobby keeps each table's cabinet once it has read it from the .vpx (VrLobby's CabinetCache, which
/// uses these names), so the manager can tell which tables the lobby hasn't read yet (PREPARE TABLES).
/// </summary>
public static class CabinetFiles
{
    /// <summary>
    /// Bump when what the lobby reads from a table changes (texture size, merging, materials, which parts), so old
    /// files are read again, and the manager says the tables need preparing again. A change to the saved toys alone
    /// (VrLobby's ToyCache.Version) brings that offer back only if this is bumped too.
    /// </summary>
    public const int Version = 29; // 29: hidden rails kept when only their screws are in the VR collection (Ghostbusters LE); 28: hidden side rails and lockdown bar kept when the cabinet has no others (Turtles); 27: parts the script hides in VR left out (Creature from the Black Lagoon's desktop lockdown bar); 26: that rule kept off cabinet parts (Pokemon lost its legs and coin door); 25: table-sized parts with no picture dropped (Dark Princess's Primitive52); 24: hidden DMD decals dropped (24, Transformers: they covered the speakers), the VR backglass a script shows outside the VR collection kept (Dukes of Hazzard), playfield glass named by its material dropped (Walking Dead), group-prefixed VLM lightmaps dropped (Iron Man); 23: no lightmaps among the edge parts, a VR kit board kept where it reaches past the art; 22: back boards up to 10% in from the back edge, a flat upright picture among them (Dungeons & Dragons's Backdrop); 21: dropped back boards not taken back as edge parts; 20: a VR kit board over the table's art board dropped (Elvira's Pincab_Backwall); 19: flat parts mounted on the back board (Elvira's MSWall and dead heads); 18: parts the script always shows count as shown (Elvira's printed inner walls); 17: edge parts only on the playfield, not the VR room; 16: the table's playfield-edge parts kept too (edge: surfaces, for the default cabinet's walls); 15: back art starting just above the playfield stretched down to it (JAWS's Wall15); 14: see-through parts aren't taken as side boards (JAWS's clear guards); 13: the low wooden side boards on the playfield's edges (JAWS's Wall98, AC/DC's sidewood); 12: an untextured back board stays unless a textured one covers it (JAWS's black Wall007 under Wall15's art); 11: near-identical copies dropped (AC/DC's second front panel), back boards judged with the script's pictures and only against a board in the same place; 10: walls' outward faces, parts found by place capped and de-duplicated, hidden back boards dropped, script images only from plain assignments; 9: playfield at the table's own slope (SLOP/SLPX), not the legs'; 8: parts read by place and from VPX walls (back boards), VPW baked back boards, camel-case "Cab" parts (AC/DC's TAFCabLeft/Right/Front), pictures the script sets; 4: cabinets tipped forward to stand on all four legs, and the playfield slope; 5: the table's own playfield walls; 6: alpha read by RealCabinetLoader.AlphaOf; 7: VR cabinet collections

    /// <summary>A cabinet file starts with this, then <see cref="Version"/>.</summary>
    public static ReadOnlySpan<byte> Magic => "VTMCAB"u8;

    public static string DefaultDir => LobbyFiles.Cabinets;

    public static string FileFor(string vpx, string dir) =>
        Path.Combine(
            dir,
            Convert.ToHexString(
                SHA1.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(vpx).ToLowerInvariant()))
            ) + ".cab"
        );

    /// <summary>A table whose cabinet the lobby reads from its .vpx (a VPX table with its file there).</summary>
    public static bool HasCabinet(InstalledTable t) =>
        !t.IsIncomplete
        && t.Manifest.Engine == TableManifest.Vpx
        && t.TablePath.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
        && File.Exists(t.TablePath);

    /// <summary>
    /// How many of these tables PREPARE TABLES has still to read: those never read (no cabinet file), and those
    /// whose file an older <see cref="Version"/> wrote. Reads only each file's header. (A table updated since it was
    /// read counts as read here; PREPARE TABLES itself checks that and reads it again.)
    /// </summary>
    public static (int Never, int Outdated) Unprepared(
        IEnumerable<InstalledTable> tables,
        string? dir = null
    )
    {
        dir ??= DefaultDir;
        int never = 0,
            outdated = 0;
        foreach (
            var vpx in tables
                .Where(HasCabinet)
                .Select(t => t.TablePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        )
        {
            var file = FileFor(vpx, dir);
            if (!File.Exists(file))
            {
                never++;
            }
            else if (VersionOf(file) != Version)
            {
                outdated++;
            }
        }
        return (never, outdated);
    }

    /// <summary>The version in a cabinet file's header (after its magic), or null when it can't be read.</summary>
    static int? VersionOf(string file)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(file));
            return r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) ? r.ReadInt32() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
