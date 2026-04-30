using MdmTooling.Core.Formats;
using Xunit;

namespace MdmTooling.Tests;

public class AsmBuildReaderTests
{
    private const string Asm615   = @"D:\MDM\MDM_Data\Tooling\Assemblies\ASM_615_301;1.AsmBuild";
    private const string Asm162   = @"D:\MDM\MDM_Data\Tooling\Assemblies\ASM_162_420_009;1.AsmBuild";

    [Fact]
    public void Asm615_DecodesHeaderCorrectly()
    {
        Skip.IfNot(File.Exists(Asm615));
        var doc = new AsmBuildReader().Read(Asm615);
        Assert.Equal("ASM 615.301;1",  doc.FullName);
        Assert.Equal("615.301",        doc.PartNumber);
        Assert.Equal("655.388",        doc.Reference);
        Assert.Equal("Kaiser D18 H7",  doc.Description);
        Assert.Equal(2, doc.Children.Count);
        Assert.Equal("615.252", doc.Children[0].PartNumber);
        Assert.Equal("112.125", doc.Children[1].PartNumber);
    }

    [Fact]
    public void Asm162_HasThreeChildren()
    {
        Skip.IfNot(File.Exists(Asm162));
        var doc = new AsmBuildReader().Read(Asm162);
        Assert.Equal("ASM 162.420.009;1", doc.FullName);
        Assert.Equal("Plattenhalter",     doc.Description);
        Assert.Equal(3, doc.Children.Count);
        Assert.Equal("142.420.000", doc.Children[0].PartNumber);
        Assert.Equal("122.550.421", doc.Children[1].PartNumber);
        Assert.Equal("102.063.551", doc.Children[2].PartNumber);
    }
}
