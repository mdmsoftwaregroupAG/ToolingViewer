namespace MdmTooling.Core.Models;

public readonly record struct BoundingBox(
    float MinX, float MinY, float MinZ,
    float MaxX, float MaxY, float MaxZ)
{
    public float SizeX => MaxX - MinX;
    public float SizeY => MaxY - MinY;
    public float SizeZ => MaxZ - MinZ;
    public bool IsEmpty => SizeX == 0 && SizeY == 0 && SizeZ == 0;

    public static BoundingBox Empty => new(0, 0, 0, 0, 0, 0);

    public override string ToString()
        => $"[{MinX:F3},{MinY:F3},{MinZ:F3} -> {MaxX:F3},{MaxY:F3},{MaxZ:F3}]";
}
