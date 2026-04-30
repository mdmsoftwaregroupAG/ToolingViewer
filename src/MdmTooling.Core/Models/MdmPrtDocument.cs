namespace MdmTooling.Core.Models;

public sealed class MdmPrtDocument
{
    public required string SourcePath { get; init; }
    public int FileSize { get; init; }

    public required string FormatMarker { get; init; }
    public BoundingBox BoundingBox { get; init; }
    public int BodyCount { get; init; }
    public int MeshDataOffset { get; init; }

    /// Combined mesh (all bodies concatenated) — Backward-compat.
    public MeshData? Mesh { get; init; }

    /// Per-body data: name, eigene Bbox, eigene Material-Farben, eigenes Sub-Mesh.
    /// Wenn vorhanden, liefert es Renderer-relevante Per-Body-Information.
    public IReadOnlyList<BodyData>? Bodies { get; init; }
}

public sealed class BodyData
{
    public required string Name { get; init; }
    public BoundingBox Bbox { get; init; }
    public int VertexCount { get; init; }
    public int MeshFileOffset { get; init; }      // byte offset im File wo das Body-Mesh startet
    public Rgb AmbientColor { get; init; }
    public Rgb DiffuseColor { get; init; }
    public Rgb SpecularColor { get; init; }
    public Rgb EmissiveColor { get; init; }
    public float Shininess { get; init; }
    public float Transparency { get; init; }
    public MeshData? Mesh { get; init; }
}

public readonly record struct Rgb(byte R, byte G, byte B);

public sealed class MeshData
{
    public IReadOnlyList<float> RawFloats { get; init; } = Array.Empty<float>();
    public bool Decoded { get; init; }

    /// Decoded vertex positions (length = VertexCount * 3, layout x,y,z,x,y,z,...)
    public float[] Positions { get; init; } = Array.Empty<float>();
    /// Decoded vertex normals (same layout as Positions; length = VertexCount * 3)
    public float[] Normals { get; init; } = Array.Empty<float>();
    /// Triangle indices into the Positions/Normals arrays. Empty when triangulation could not be derived.
    public int[] Triangles { get; init; } = Array.Empty<int>();
    public int VertexCount => Positions.Length / 3;
    public int TriangleCount => Triangles.Length / 3;
}
