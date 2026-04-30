using MdmTooling.Core.Formats;
using Xunit;

namespace MdmTooling.Tests;

public class MdmPrtReaderTests
{
    private const string Cad655   = @"D:\MDM\MDM_Data\Tooling\MdmPart\CAD_655_388.MdmPrt";
    private const string Cad615   = @"D:\MDM\MDM_Data\Tooling\MdmPart\CAD_615_301.MdmPrt";
    private const string Cad162   = @"D:\MDM\MDM_Data\Tooling\MdmPart\CAD_162_420_009.MdmPrt";

    [Fact]
    public void Cad655_HeaderDecodes()
    {
        Skip.IfNot(File.Exists(Cad655));
        var doc = new MdmPrtReader().Read(Cad655);
        Assert.Equal("MDM Tool Partfile V1.21", doc.FormatMarker);
        Assert.Equal(1, doc.BodyCount);
        Assert.True(doc.MeshDataOffset > 0);
        Assert.False(doc.BoundingBox.IsEmpty);
    }

    [Fact]
    public void Cad162_HasThreeBodies()
    {
        Skip.IfNot(File.Exists(Cad162));
        var doc = new MdmPrtReader().Read(Cad162);
        Assert.Equal(3, doc.BodyCount);
    }

    [Fact]
    public void Cad615_BoundingBoxIsRealistic()
    {
        Skip.IfNot(File.Exists(Cad615));
        var doc = new MdmPrtReader().Read(Cad615);
        var bb = doc.BoundingBox;
        Assert.True(bb.SizeX is > 0 and < 1000);
        Assert.True(bb.SizeY is > 0 and < 1000);
        Assert.True(bb.SizeZ is > 0 and < 1000);
    }
}
