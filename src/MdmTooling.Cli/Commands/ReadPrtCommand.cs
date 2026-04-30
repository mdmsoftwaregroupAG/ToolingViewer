using MdmTooling.Core.Formats;

namespace MdmTooling.Cli.Commands;

public static class ReadPrtCommand
{
    public static int Run(string filePath, bool decodeMesh)
    {
        if (!File.Exists(filePath))
        {
            Console.Error.WriteLine($"File not found: {filePath}");
            return 1;
        }

        var reader = new MdmPrtReader();
        var doc = reader.Read(filePath, decodeMesh);

        Console.WriteLine($"=== {Path.GetFileName(filePath)} ({doc.FileSize} bytes) ===");
        Console.WriteLine($"Marker     : {doc.FormatMarker}");
        Console.WriteLine($"Bbox       : {doc.BoundingBox}");
        Console.WriteLine($"Bodies     : {doc.BodyCount}");
        Console.WriteLine($"Mesh @     : 0x{doc.MeshDataOffset:X4} ({doc.MeshDataOffset})");
        if (doc.Mesh is not null)
            Console.WriteLine($"Mesh floats: {doc.Mesh.RawFloats.Count} (decoded={doc.Mesh.Decoded})");
        return 0;
    }
}
