using MdmTooling.Core.Formats;

namespace MdmTooling.Cli.Commands;

public static class ReadAsmCommand
{
    public static int Run(string filePath)
    {
        if (!File.Exists(filePath))
        {
            Console.Error.WriteLine($"File not found: {filePath}");
            return 1;
        }

        var reader = new AsmBuildReader();
        var doc = reader.Read(filePath);

        Console.WriteLine($"=== {Path.GetFileName(filePath)} ({doc.FileSize} bytes) ===");
        Console.WriteLine($"Full name   : {doc.FullName}");
        Console.WriteLine($"Part number : {doc.PartNumber}");
        Console.WriteLine($"Reference   : {doc.Reference}");
        Console.WriteLine($"Code        : {doc.Code}");
        Console.WriteLine($"Description : {doc.Description}");
        Console.WriteLine($"Header floats: {doc.HeaderFloats.Count}");
        Console.WriteLine($"Children    : {doc.Children.Count}");

        Console.WriteLine();
        Console.WriteLine("=== Header floats ===");
        for (int i = 0; i < doc.HeaderFloats.Count; i++)
        {
            float f = doc.HeaderFloats[i];
            Console.WriteLine($"  [{i,3}] {f,15:F4}");
        }

        for (int i = 0; i < doc.Children.Count; i++)
        {
            var c = doc.Children[i];
            Console.WriteLine();
            Console.WriteLine($"=== Child [{i + 1}] {c.PartNumber}  @0x{c.Offset:X4}  ({c.Floats.Count} floats) ===");
            if (c.BackInterface is { } bi)
                Console.WriteLine($"    BackInterface  : ({bi.X:F4}, {bi.Y:F4}, {bi.Z:F4})");
            if (c.FrontInterface is { } fi)
                Console.WriteLine($"    FrontInterface : ({fi.X:F4}, {fi.Y:F4}, {fi.Z:F4})");
            if (c.Bbox is { } bb)
                Console.WriteLine($"    Bbox           : ({bb.MinX:F4}, {bb.MinY:F4}, {bb.MinZ:F4}) → ({bb.MaxX:F4}, {bb.MaxY:F4}, {bb.MaxZ:F4})");
            if (c.MountPosition is { } mp)
                Console.WriteLine($"    MountPosition  : ({mp.X:F4}, {mp.Y:F4}, {mp.Z:F4})");
            if (c.MountRotAngleZ.HasValue)
                Console.WriteLine($"    MountRotAngleZ : {c.MountRotAngleZ:F4}");
            if (c.MountPlaneAngle.HasValue)
                Console.WriteLine($"    MountPlaneAngle: {c.MountPlaneAngle:F4}");
            if (c.MountTiltAngleX.HasValue)
                Console.WriteLine($"    MountTiltAngleX: {c.MountTiltAngleX:F4}");
            for (int j = 0; j < c.Floats.Count; j++)
            {
                Console.WriteLine($"  [{j,3}] {c.Floats[j],15:F4}");
            }
        }
        return 0;
    }
}
