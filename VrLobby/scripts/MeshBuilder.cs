using Godot;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>Joins VPX parts into one set of vertex arrays, so a group that shares a material is one surface.</summary>
static class MeshBuilder
{
    public static (Vector3[] Verts, Vector3[] Norms, Vector2[] Uvs, int[] Idx) Merge(
        IEnumerable<VpxCabinetPart> parts
    )
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var idx = new List<int>();
        foreach (var part in parts)
        {
            var start = verts.Count;
            for (var i = 0; i < part.VertexCount; i++)
            {
                verts.Add(
                    new Vector3(
                        part.Positions[i * 3],
                        part.Positions[i * 3 + 1],
                        part.Positions[i * 3 + 2]
                    )
                );
                norms.Add(
                    new Vector3(
                        part.Normals[i * 3],
                        part.Normals[i * 3 + 1],
                        part.Normals[i * 3 + 2]
                    )
                );
                uvs.Add(new Vector2(part.Uvs[i * 2], part.Uvs[i * 2 + 1]));
            }
            foreach (var k in part.Indices)
            {
                idx.Add(start + k);
            }
        }
        return (verts.ToArray(), norms.ToArray(), uvs.ToArray(), idx.ToArray());
    }
}
