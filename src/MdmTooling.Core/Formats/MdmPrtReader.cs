using System.Text;
using MdmTooling.Core.Models;
using MdmTooling.Core.Util;

namespace MdmTooling.Core.Formats;

/// Reader for proprietary .MdmPrt 3D part files.
/// Format (reverse-engineered):
///   [0x000] UTF-16LE marker "MDM Tool Partfile V1.21" (zero-padded, 0x168 bytes total)
///   [0x168] 6x float32  bounding box: minX,minY,minZ,maxX,maxY,maxZ
///   [0x180] int32       body count (number of mesh sections)
///   [0x184] int32       file offset to start of mesh data
///   [...]   floats      mesh data (vertices/normals/triangles - layout TBD, V1 keeps as raw floats)
public sealed class MdmPrtReader
{
    public const int BoundingBoxOffset = 0x168;
    public const int BodyCountOffset   = 0x180;
    public const int MeshOffsetOffset  = 0x184;
    public const int HeaderStringMaxBytes = BoundingBoxOffset; // marker lives in this region

    // ---- Per-body record (reverse engineered) ----------------------------------
    // First body record starts at FirstBodyOffset; each record is BodyRecordSize
    // bytes long. Layout RELATIVE to record start:
    //   0x000  ASCII name, NUL-terminated within 40 bytes
    //   0x028  int32 marker (always 1)
    //   0x02C  4×4 transform matrix (16 floats)
    //   0x06C  bbox (6 floats: minX,minY,minZ, maxX,maxY,maxZ)
    //   0x084  int32 — file-byte offset where THIS body's mesh data starts
    //   0x088  int32 — vertex count for THIS body (each vertex = 24 bytes)
    //   0x08C  RGBA Ambient   (4 floats 0..1)
    //   0x09C  RGBA Diffuse   (4 floats)
    //   0x0AC  RGBA Specular  (4 floats)
    //   0x0BC  RGBA Emissive  (4 floats)
    //   0x0CC  float Shininess
    //   0x0D0  float Transparency
    //   0x0D4..0x147 padding/zeros
    private const int FirstBodyOffset = 0x200;
    private const int BodyRecordSize  = 0x148;
    private const int BodyOffName       = 0x000;
    private const int BodyNameMaxBytes  = 40;
    private const int BodyOffBbox       = 0x06C;
    private const int BodyOffMeshStart  = 0x084;
    private const int BodyOffVertexCnt  = 0x088;
    private const int BodyOffAmbient    = 0x08C;
    private const int BodyOffDiffuse    = 0x09C;
    private const int BodyOffSpecular   = 0x0AC;
    private const int BodyOffEmissive   = 0x0BC;
    private const int BodyOffShininess  = 0x0CC;
    private const int BodyOffTrans      = 0x0D0;

    public MdmPrtDocument Read(string path, bool decodeMesh = false)
    {
        var bytes = File.ReadAllBytes(path);
        return Parse(bytes, path, decodeMesh);
    }

    public MdmPrtDocument Parse(byte[] bytes, string sourcePath = "", bool decodeMesh = false)
    {
        var span = bytes.AsSpan();
        if (span.Length < BoundingBoxOffset + 24 + 8)
            throw new InvalidDataException("File too small to be a valid .MdmPrt");

        var marker = ReadMarker(span);

        var bbox = new BoundingBox(
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 0),
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 4),
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 8),
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 12),
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 16),
            BinaryReaderEx.ReadFloat(span, BoundingBoxOffset + 20));

        int bodyCount = BinaryReaderEx.ReadInt32(span, BodyCountOffset);
        int meshOffset = BinaryReaderEx.ReadInt32(span, MeshOffsetOffset);

        MeshData? mesh = null;
        IReadOnlyList<BodyData>? bodies = null;
        if (decodeMesh)
        {
            mesh = TryDecodeMesh(span, bytes.Length, bbox);
            bodies = TryParseBodies(span, bodyCount, bytes.Length);
        }

        return new MdmPrtDocument
        {
            SourcePath     = sourcePath,
            FileSize       = bytes.Length,
            FormatMarker   = marker,
            BoundingBox    = bbox,
            BodyCount      = bodyCount,
            MeshDataOffset = meshOffset,
            Mesh           = mesh,
            Bodies         = bodies,
        };
    }

    /// Parst je Body Name + Bbox + Material-Farben + Sub-Mesh aus den per-body
    /// Records ab FirstBodyOffset. Das Sub-Mesh wird aus dem File-Mesh-Block
    /// extrahiert. Wichtig: das Feld @0x084 (BodyOffMeshStart) ist NICHT zuverlässig
    /// — bei single-body Files enthält es konstant 0x200 statt eines echten Offsets.
    /// Wir berechnen die Per-Body-Offsets stattdessen sequentiell aus den
    /// Vertex-Counts.
    private static IReadOnlyList<BodyData>? TryParseBodies(ReadOnlySpan<byte> data, int bodyCount, int fileLen)
    {
        if (bodyCount <= 0) return null;
        if (FirstBodyOffset + bodyCount * BodyRecordSize > fileLen) return null;

        var result = new List<BodyData>(bodyCount);
        int currentMeshStart = FirstBodyOffset + bodyCount * BodyRecordSize;

        for (int i = 0; i < bodyCount; i++)
        {
            int b = FirstBodyOffset + i * BodyRecordSize;

            // Name (ASCII, NUL-terminiert, max 40 Bytes)
            int nameEnd = 0;
            while (nameEnd < BodyNameMaxBytes && data[b + BodyOffName + nameEnd] != 0) nameEnd++;
            var name = System.Text.Encoding.UTF8.GetString(data.Slice(b + BodyOffName, nameEnd));

            // Bbox
            var bb = new BoundingBox(
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 0),
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 4),
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 8),
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 12),
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 16),
                BinaryReaderEx.ReadFloat(data, b + BodyOffBbox + 20));

            int vCount    = BinaryReaderEx.ReadInt32(data, b + BodyOffVertexCnt);
            int meshStart = currentMeshStart;

            // Plausibilitäts-Check: Mesh-Range muss in der Datei liegen + Triangle-Soup.
            if (vCount <= 0 || vCount % 3 != 0 || meshStart + vCount * 24 > fileLen)
            {
                vCount = 0;
            }
            else
            {
                currentMeshStart += vCount * 24;
            }

            var amb = ReadRgba(data, b + BodyOffAmbient);
            var dif = ReadRgba(data, b + BodyOffDiffuse);
            var spc = ReadRgba(data, b + BodyOffSpecular);
            var ems = ReadRgba(data, b + BodyOffEmissive);
            var shi = BinaryReaderEx.ReadFloat(data, b + BodyOffShininess);
            var trn = BinaryReaderEx.ReadFloat(data, b + BodyOffTrans);

            // Sub-Mesh extrahieren
            MeshData? subMesh = null;
            if (vCount > 0)
            {
                var positions = new float[vCount * 3];
                var normals   = new float[vCount * 3];
                for (int v = 0; v < vCount; v++)
                {
                    int off = meshStart + v * 24;
                    normals[v * 3 + 0]   = BinaryReaderEx.ReadFloat(data, off + 0);
                    normals[v * 3 + 1]   = BinaryReaderEx.ReadFloat(data, off + 4);
                    normals[v * 3 + 2]   = BinaryReaderEx.ReadFloat(data, off + 8);
                    positions[v * 3 + 0] = BinaryReaderEx.ReadFloat(data, off + 12);
                    positions[v * 3 + 1] = BinaryReaderEx.ReadFloat(data, off + 16);
                    positions[v * 3 + 2] = BinaryReaderEx.ReadFloat(data, off + 20);
                }
                int triCount = vCount / 3;
                var triangles = new int[triCount * 3];
                for (int t = 0; t < triangles.Length; t++) triangles[t] = t;
                subMesh = new MeshData
                {
                    Positions = positions,
                    Normals = normals,
                    Triangles = triangles,
                    Decoded = true,
                };
            }

            result.Add(new BodyData
            {
                Name = name,
                Bbox = bb,
                MeshFileOffset = meshStart,
                VertexCount = vCount,
                AmbientColor = amb,
                DiffuseColor = dif,
                SpecularColor = spc,
                EmissiveColor = ems,
                Shininess = shi,
                Transparency = trn,
                Mesh = subMesh,
            });
        }
        return result;
    }

    private static Rgb ReadRgba(ReadOnlySpan<byte> data, int offset)
    {
        // RGBA-floats 0..1 → RGB-Bytes 0..255 (Alpha ignorieren — wir verwenden
        // Transparency separat).
        float r = BinaryReaderEx.ReadFloat(data, offset + 0);
        float g = BinaryReaderEx.ReadFloat(data, offset + 4);
        float b = BinaryReaderEx.ReadFloat(data, offset + 8);
        return new Rgb(ColorByte(r), ColorByte(g), ColorByte(b));
    }

    private static byte ColorByte(float f) => (byte)Math.Clamp(MathF.Round(f * 255f), 0f, 255f);

    /// Decodes the mesh by working backwards from the end of the file.
    /// Layout (verified against 1, 2, 3, 16-body files):
    ///   The trailing portion of the file is a triangle-soup vertex stream.
    ///   Each vertex = 6 float32: (Nx, Ny, Nz, Vx, Vy, Vz).
    ///   Vertex count = scan back from EOF while (Nx,Ny,Nz) has magnitude ≈ 1.
    ///   Vertex count is always divisible by 3 (sequential triangle-soup, no separate indices).
    /// The MeshDataOffset field in the header is NOT the mesh start — for multi-body files it
    /// points somewhere in the middle. We ignore it and detect the start dynamically.
    private static MeshData? TryDecodeMesh(ReadOnlySpan<byte> data, int fileLen, BoundingBox bbox)
    {
        if (fileLen < 24) return null;

        int vertexCount = 0;
        int off = fileLen - 24;
        while (off >= 0)
        {
            float nx = BinaryReaderEx.ReadFloat(data, off + 0);
            float ny = BinaryReaderEx.ReadFloat(data, off + 4);
            float nz = BinaryReaderEx.ReadFloat(data, off + 8);
            float mag2 = nx * nx + ny * ny + nz * nz;
            if (mag2 < 0.95f || mag2 > 1.05f) break;
            vertexCount++;
            off -= 24;
        }

        if (vertexCount < 3) return null;
        if (vertexCount % 3 != 0)
        {
            // Trim a few trailing partial vertices if needed (defensive).
            vertexCount -= vertexCount % 3;
            if (vertexCount < 3) return null;
        }

        int dataStart = fileLen - vertexCount * 24;
        var positions = new float[vertexCount * 3];
        var normals   = new float[vertexCount * 3];
        for (int i = 0; i < vertexCount; i++)
        {
            int b = dataStart + i * 24;
            normals[i * 3 + 0]   = BinaryReaderEx.ReadFloat(data, b + 0);
            normals[i * 3 + 1]   = BinaryReaderEx.ReadFloat(data, b + 4);
            normals[i * 3 + 2]   = BinaryReaderEx.ReadFloat(data, b + 8);
            positions[i * 3 + 0] = BinaryReaderEx.ReadFloat(data, b + 12);
            positions[i * 3 + 1] = BinaryReaderEx.ReadFloat(data, b + 16);
            positions[i * 3 + 2] = BinaryReaderEx.ReadFloat(data, b + 20);
        }

        int triCount = vertexCount / 3;
        var triangles = new int[triCount * 3];
        for (int i = 0; i < triangles.Length; i++) triangles[i] = i;

        return new MeshData
        {
            Positions = positions,
            Normals = normals,
            Triangles = triangles,
            Decoded = true,
        };
    }

    private static string ReadMarker(ReadOnlySpan<byte> data)
    {
        // Marker is UTF-16LE, terminated by 0x00 0x00. Search up to HeaderStringMaxBytes.
        int end = 0;
        while (end + 1 < HeaderStringMaxBytes)
        {
            if (data[end] == 0 && data[end + 1] == 0) break;
            end += 2;
        }
        return Encoding.Unicode.GetString(data.Slice(0, end));
    }
}
