namespace MdmTooling.Core.Models;

public sealed class AsmBuildDocument
{
    public required string SourcePath { get; init; }
    public int FileSize { get; init; }

    public required string FullName { get; init; }
    public required string PartNumber { get; init; }
    public required string Reference { get; init; }
    public required string Code { get; init; }
    public required string Description { get; init; }

    public IReadOnlyList<float> HeaderFloats { get; init; } = Array.Empty<float>();

    public IReadOnlyList<AsmBuildChild> Children { get; init; } = Array.Empty<AsmBuildChild>();
}

public sealed class AsmBuildChild
{
    public required string PartNumber { get; init; }
    public int Offset { get; init; }
    public IReadOnlyList<float> Floats { get; init; } = Array.Empty<float>();

    /// Erstes Position-Triple im Child-Record (Floats[13..15]). Bei Drehmeissel-
    /// Assemblies enthaelt das Y/Z den Cross-Section-Offset des Halters
    /// relativ zum HSK-Adapter — z.B. (125, -25, -12.5) fuer einen
    /// 25x25mm-Halter wie PDJNL2525M11. Bei koaxialen Tools (Bohrstange,
    /// Fraeser) sind Y/Z null.
    public (float X, float Y, float Z)? BackInterface =>
        Floats.Count >= 16 ? (Floats[13], Floats[14], Floats[15]) : null;

    /// Zweites Position-Triple (Floats[16..18]) — typischerweise gleicher
    /// Cross-Offset wie BackInterface aber anderes axiales X.
    public (float X, float Y, float Z)? FrontInterface =>
        Floats.Count >= 19 ? (Floats[16], Floats[17], Floats[18]) : null;

    /// BBox des Childs in lokalen Koordinaten — Floats[19..24] = (MinX, MinY,
    /// MinZ, MaxX, MaxY, MaxZ).
    public (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ)? Bbox =>
        Floats.Count >= 25
            ? (Floats[19], Floats[20], Floats[21], Floats[22], Floats[23], Floats[24])
            : null;

    /// Position der mounted Wendeplatte relativ zum Halter (Floats[85..87]).
    /// Reihenfolge entspricht DB ToolMountInsert: (PositionZ, PositionX,
    /// PositionY) = MDM (X, Y, Z). Nur in Records mit ≥88 Floats.
    public (float X, float Y, float Z)? MountPosition =>
        Floats.Count >= 88 ? (Floats[85], Floats[86], Floats[87]) : null;

    /// Wendeplatte: RotAngleZ (Step-Winkel um Werkzeugachse zwischen Kopien),
    /// Floats[88].
    public float? MountRotAngleZ =>
        Floats.Count >= 89 ? Floats[88] : null;

    /// Wendeplatte: RotAngleXY ("Winkel Plane"), Floats[89].
    public float? MountPlaneAngle =>
        Floats.Count >= 90 ? Floats[89] : null;

    /// Wendeplatte: TiltAngle X ("Kippwinkel X"), Floats[112].
    public float? MountTiltAngleX =>
        Floats.Count >= 113 ? Floats[112] : null;
}
