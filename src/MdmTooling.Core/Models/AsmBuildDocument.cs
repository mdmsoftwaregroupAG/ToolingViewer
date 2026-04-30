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
}
