using System.Text.Json;
using System.Text.Json.Serialization;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Gtc.Models;
using MdmTooling.Gtc.Native;

namespace MdmTooling.Gtc;

public sealed record GtcExportOptions(
    string OutputDirectory,
    string? PropertyMappingPath = null,
    string? GtcDllDirectory = null,
    string? AssetSearchPath = null,
    string? StepDir = null,
    string? PictureDir = null,
    string? DrawingDir = null,
    string? AssembliesDir = null,
    bool   StrictValidation = false,
    bool   GenerateZip = true,
    /// Override-Map: kanonischer Asset-Name (z.B. "CAD_AXD4000-063A05RA.stp") →
    /// Pfad zu einer pre-prozessierten Datei. Wird im Staging vor der normalen
    /// DocumentResolver-Auflösung geprüft. Beispiel: für Multifunktionsfräser-
    /// Assemblies wird eine merged.stp mit eingebackenen Wendeplatten-Geometrien
    /// vorgeneriert und über diesen Override eingeschleust, anstatt die Original-
    /// Cutter-STP zu kopieren.
    IReadOnlyDictionary<string, string>? StepOverrides = null);

public sealed record GtcExportResult(
    string CatalogJsonPath,
    GtcConvertResult? ConverterResult);

/// High-level orchestration: DB → catalog.json → mdm_gtcparser.dll → ZIP.
public class GtcExporter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly CatalogBuilder _builder;

    public GtcExporter(CatalogBuilder builder) => _builder = builder;

    public Catalog BuildCatalog(AssemblyWithChildren input, CatalogBuilder.StackerOutput? stack = null)
        => _builder.Build(input, stack);

    public GtcExportResult Export(AssemblyWithChildren input, GtcExportOptions opt, CatalogBuilder.StackerOutput? stack = null)
    {
        Directory.CreateDirectory(opt.OutputDirectory);
        var catalog = _builder.Build(input, stack);
        var jsonPath = Path.Combine(opt.OutputDirectory, "catalog.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(catalog, JsonOpts));

        // The DLL only accepts ONE asset_search_path, but the MDM data has STP / DXF /
        // pictures in 3 different directories. Stage every file referenced by the
        // catalog into a single flat folder under outputDir/_assets so the converter
        // can resolve all of them in one place.
        var stagingDir = StageAssets(catalog, opt, _builder.Resolver);

        GtcConvertResult? convertResult = null;
        if (!string.IsNullOrEmpty(opt.GtcDllDirectory) && File.Exists(Path.Combine(opt.GtcDllDirectory, GtcParserNative.DllName)))
        {
            var assetPath = stagingDir ?? opt.AssetSearchPath;
            using var converter = new GtcConverter(
                opt.GtcDllDirectory,
                strictValidation: opt.StrictValidation,
                generateZip:     opt.GenerateZip,
                collectAssets:   !string.IsNullOrEmpty(assetPath),
                assetSearchPath: assetPath);
            convertResult = converter.Convert(jsonPath, opt.OutputDirectory);
        }

        return new GtcExportResult(jsonPath, convertResult);
    }

    /// Copies every file referenced by Documents into a single flat folder so
    /// the GTC converter can resolve all assets via one search path. Each file
    /// is staged under its CANONICAL catalog name (e.g. CAD_X.stp) even if the
    /// real source is `.step`/uppercase/without "CAD_" prefix — DocumentResolver
    /// handles the variant matching.
    private static string? StageAssets(Catalog catalog, GtcExportOptions opt, DocumentResolver resolver)
    {
        var staging = Path.Combine(opt.OutputDirectory, "_assets");
        Directory.CreateDirectory(staging);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in catalog.Products)
        {
            if (p.Documents is null) continue;
            bool isAsm = string.Equals(p.ToolType, "assembly", StringComparison.OrdinalIgnoreCase);
            CopyAsset(p.Documents.Detailed3dModel, resolver, staging, seen, isAsm, opt.StepOverrides);
            CopyAsset(p.Documents.Basic3dModel,    resolver, staging, seen, isAsm, opt.StepOverrides);
            CopyAsset(p.Documents.Picture,         resolver, staging, seen, isAsm, opt.StepOverrides);
            CopyAsset(p.Documents.Drawing2d,       resolver, staging, seen, isAsm, opt.StepOverrides);
        }
        return staging;
    }

    private static void CopyAsset(string? canonicalName, DocumentResolver resolver, string stagingDir, HashSet<string> seen, bool isAssembly,
                                  IReadOnlyDictionary<string, string>? overrides = null)
    {
        if (string.IsNullOrWhiteSpace(canonicalName)) return;
        if (!seen.Add(canonicalName)) return;
        var dst = Path.Combine(stagingDir, canonicalName);
        if (overrides is not null && overrides.TryGetValue(canonicalName, out var overridePath)
            && !string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
        {
            try { File.Copy(overridePath, dst, overwrite: true); } catch { /* best-effort */ }
            return;
        }
        if (resolver.TryFindSource(canonicalName, isAssembly, out var src) && src is not null)
        {
            try { File.Copy(src, dst, overwrite: true); } catch { /* best-effort */ }
            return;
        }
        // Quelldatei fehlt → minimalen, format-validen Dummy ablegen, damit der
        // GTC-Converter die Catalog-Referenz auflösen kann.
        try { File.WriteAllBytes(dst, BuildPlaceholder(canonicalName)); } catch { }
    }

    /// Erzeugt einen minimal-validen Dateiinhalt passend zur Endung — STEP/DXF als
    /// gültige Skelett-ASCII-Datei, PNG/JPG als 1×1-Pixel-Stub.
    private static byte[] BuildPlaceholder(string canonicalName)
    {
        var ext = Path.GetExtension(canonicalName).ToLowerInvariant();
        return ext switch
        {
            ".stp" or ".step" => System.Text.Encoding.ASCII.GetBytes(MinimalStep),
            ".dxf"            => System.Text.Encoding.ASCII.GetBytes(MinimalDxf),
            ".png"            => MinimalPngBytes,
            ".jpg" or ".jpeg" => MinimalJpgBytes,
            _                 => Array.Empty<byte>(),
        };
    }

    private const string MinimalStep =
        "ISO-10303-21;\r\nHEADER;\r\n" +
        "FILE_DESCRIPTION(('placeholder'),'2;1');\r\n" +
        "FILE_NAME('','',(''),(''),'','','');\r\n" +
        "FILE_SCHEMA(('AUTOMOTIVE_DESIGN'));\r\nENDSEC;\r\n" +
        "DATA;\r\nENDSEC;\r\nEND-ISO-10303-21;\r\n";

    private const string MinimalDxf =
        "  0\r\nSECTION\r\n  2\r\nHEADER\r\n  0\r\nENDSEC\r\n" +
        "  0\r\nSECTION\r\n  2\r\nENTITIES\r\n  0\r\nENDSEC\r\n" +
        "  0\r\nEOF\r\n";

    /// 1×1 transparent PNG — 67 Bytes.
    private static readonly byte[] MinimalPngBytes = new byte[]
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x62, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    };

    /// 1×1 weiß JPG — minimal valide Baseline-JPEG (~125 Bytes).
    private static readonly byte[] MinimalJpgBytes = new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01,
        0x00, 0x01, 0x00, 0x00, 0xFF, 0xDB, 0x00, 0x43, 0x00, 0x08, 0x06, 0x06, 0x07, 0x06, 0x05, 0x08,
        0x07, 0x07, 0x07, 0x09, 0x09, 0x08, 0x0A, 0x0C, 0x14, 0x0D, 0x0C, 0x0B, 0x0B, 0x0C, 0x19, 0x12,
        0x13, 0x0F, 0x14, 0x1D, 0x1A, 0x1F, 0x1E, 0x1D, 0x1A, 0x1C, 0x1C, 0x20, 0x24, 0x2E, 0x27, 0x20,
        0x22, 0x2C, 0x23, 0x1C, 0x1C, 0x28, 0x37, 0x29, 0x2C, 0x30, 0x31, 0x34, 0x34, 0x34, 0x1F, 0x27,
        0x39, 0x3D, 0x38, 0x32, 0x3C, 0x2E, 0x33, 0x34, 0x32, 0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x01,
        0x00, 0x01, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xC4, 0x00, 0x1F, 0x00, 0x00, 0x01, 0x05, 0x01, 0x01,
        0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x04,
        0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0xFF, 0xC4, 0x00, 0x14, 0x10, 0x01, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFF, 0xDA, 0x00,
        0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00, 0xFB, 0xCF, 0xFF, 0xD9,
    };
}
