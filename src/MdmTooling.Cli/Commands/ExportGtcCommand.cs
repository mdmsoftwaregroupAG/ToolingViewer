using Microsoft.EntityFrameworkCore;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Cli.Commands;

public static class ExportGtcCommand
{
    public static async Task<int> RunAsync(AppOptions opt, string manufactId, string outputDir)
    {
        await using var db = NewContext(opt.ConnectionString);
        var repo = new AssemblyRepository(db);
        var asm = await repo.LoadAsync(manufactId);
        if (asm is null)
        {
            Console.Error.WriteLine($"Assembly not found: {manufactId}");
            return 1;
        }

        var mapping = PropertyMappingLoader.Load(opt.Paths.PropertyMapping);
        var docResolver = new DocumentResolver
        {
            StepDir = opt.Paths.StepDir,
            PictureDir = opt.Paths.PictureDir,
            DrawingDir = opt.Paths.DrawingDir,
        };
        var builder = new CatalogBuilder(mapping, docResolver);
        var exporter = new GtcExporter(builder);

        var result = exporter.Export(asm, new GtcExportOptions(
            OutputDirectory: outputDir,
            PropertyMappingPath: opt.Paths.PropertyMapping,
            GtcDllDirectory:    opt.Paths.GtcDllDir,
            AssetSearchPath:    opt.Paths.StepDir,
            StepDir:            opt.Paths.StepDir,
            PictureDir:         opt.Paths.PictureDir,
            DrawingDir:         opt.Paths.DrawingDir,
            AssembliesDir:      opt.Paths.AssembliesDir,
            StrictValidation:   false,
            GenerateZip:        true));

        Console.WriteLine($"catalog.json   : {result.CatalogJsonPath}");
        if (result.ConverterResult is { } cr)
        {
            Console.WriteLine($"Conversion     : {(cr.Success ? "OK" : "FAILED")}");
            Console.WriteLine($"Products       : {cr.ProductsWritten}/{cr.ProductsTotal}");
            if (cr.ZipPath is not null) Console.WriteLine($"ZIP            : {cr.ZipPath}");
            if (cr.OutputDir is not null) Console.WriteLine($"Output dir     : {cr.OutputDir}");
            if (cr.Error is not null) Console.WriteLine($"Error          : {cr.Error}");
            foreach (var iss in cr.Issues)
                Console.WriteLine($"  [{iss.Severity}] {iss.Code}: {iss.Message}");
            return cr.Success ? 0 : 2;
        }
        else
        {
            Console.WriteLine("(mdm_gtcparser.dll not found — only catalog.json was written)");
            return 0;
        }
    }

    private static MdmDbContext NewContext(string cs)
    {
        var opt = new DbContextOptionsBuilder<MdmDbContext>().UseSqlServer(cs).Options;
        return new MdmDbContext(opt);
    }
}
