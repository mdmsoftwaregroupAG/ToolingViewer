using Microsoft.EntityFrameworkCore;
using MdmTooling.Core.Config;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Cli.Commands;

public static class ExportGtcCommand
{
    /// Baut das GTC-Paket einer Baugruppe und schreibt es nach <paramref name="outputDir"/>.
    ///
    /// Zero-config (wie der Viewer): NET_PATH aus der Registry
    /// HKLM\SOFTWARE\MDM\NET_PATH lesen, daraus den festen Tooling-Verzeichnisbaum
    /// und den DB-Connection-String (NET_PATH\MdmConfig.xml) ableiten. Die GTC-
    /// Converter-DLL (mdm_gtcparser.dll) muss NEBEN dieser EXE liegen.
    ///
    /// Nutzt denselben <see cref="GtcBuildService"/> wie der Viewer — Patches +
    /// Stacker + StepOverrides identisch. Standardmäßig erzeugt die CLI nur das ZIP;
    /// die GO2cam-Übergabe macht dann die aufrufende Software. Mit
    /// <paramref name="signalGo2Cam"/> (CLI: --go2cam) stößt die CLI GO2cam selbst an
    /// (siehe <see cref="Go2CamSignal"/>) — dafür muss <paramref name="outputDir"/>
    /// GO2cams Transfer-Verzeichnis (ZZPDMGTC) sein.
    public static async Task<int> RunAsync(string manufactId, string outputDir, bool signalGo2Cam = false, int? mdmOpNo = null)
    {
        var netPath = MdmEnvironment.ReadNetPath();
        if (string.IsNullOrEmpty(netPath))
        {
            Console.Error.WriteLine(@"NET_PATH nicht gefunden (HKLM\SOFTWARE\MDM\NET_PATH) — ist MDM installiert?");
            return 1;
        }
        Console.Error.WriteLine($"[mdm] NET_PATH: {netPath}");

        string connectionString;
        try
        {
            connectionString = MdmConfigReader.BuildConnectionString(MdmEnvironment.MdmConfigXmlPath(netPath));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"MdmConfig.xml konnte nicht gelesen werden: {ex.Message}");
            return 1;
        }

        var tooling = MdmEnvironment.ResolveToolingPaths(netPath);
        var paths = new GtcBuildPaths(
            StepDir:             tooling.StepDir,
            PartsDir:            tooling.PartsDir,
            AssembliesDir:       tooling.AssembliesDir,
            PictureDir:          tooling.PictureDir,
            DrawingDir:          tooling.DrawingDir,
            PropertyMappingPath: tooling.PropertyMapping,
            GtcDllDir:           AppContext.BaseDirectory); // mdm_gtcparser.dll liegt neben der EXE

        await using var db = NewContext(connectionString);
        var repo = new AssemblyRepository(db);
        var asm = await repo.LoadAsync(manufactId);
        if (asm is null)
        {
            Console.Error.WriteLine($"Assembly not found: {manufactId}");
            return 1;
        }

        Console.Error.WriteLine($"[mdm] PropertyMap : {paths.PropertyMappingPath}");
        Console.Error.WriteLine($"[mdm] GtcDllDir   : {paths.GtcDllDir}");

        // GO2cam-„specific number": wenn eine MDM-OP übergeben wurde, die CAM-/
        // Maschinen-Werkzeugnummer (Tool_NcLists.T_NO) für diese Baugruppe auflösen.
        // Sie landet als specific_number im Katalog → ALIAS_IDENTIFICATION
        // „GO2SpecificNumber". Ohne --mdm-op bleibt das Feld leer (kein Alias).
        string? specificNumber = null;
        if (mdmOpNo is { } opNo)
        {
            var (toolNo, matchCount) = await repo.ResolveToolNoAsync(manufactId, opNo);
            if (toolNo is { } tno)
            {
                specificNumber = tno.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Console.Error.WriteLine($"[mdm] SpecificNo : T_NO {specificNumber} (MDM-OP {opNo}, Tool_NcLists)");
                if (matchCount > 1)
                    Console.Error.WriteLine(
                        $"[mdm] Warnung: Baugruppe kommt in MDM-OP {opNo} {matchCount}× vor — " +
                        $"erste T_NO in CAM-Reihenfolge ({specificNumber}) verwendet.");
            }
            else
            {
                Console.Error.WriteLine(
                    $"[mdm] Warnung: keine T_NO für '{manufactId}' in MDM-OP {opNo} gefunden " +
                    "(Baugruppe nicht in der OP oder T_NO leer) — specific number bleibt leer.");
            }
        }

        // property_mapping.json ist Pflicht: ohne sie liefert der Loader still ein
        // leeres Mapping und der GTC-Build liefe ohne jede Val→Property-Übersetzung
        // (leere/falsche Produkte) durch. Deshalb hier hart abbrechen statt schweigen.
        if (!File.Exists(paths.PropertyMappingPath))
        {
            Console.Error.WriteLine(
                $"property_mapping.json nicht gefunden: {paths.PropertyMappingPath}");
            Console.Error.WriteLine(
                "Die Datei wird aus NET_PATH abgeleitet und muss dort liegen. " +
                "Ohne sie gibt es keine Val→Property-Übersetzung — Export abgebrochen.");
            return 1;
        }

        PropertyMappingFile mapping;
        try
        {
            mapping = PropertyMappingLoader.Load(paths.PropertyMappingPath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"property_mapping.json ist ungültig ({paths.PropertyMappingPath}): {ex.Message}");
            return 1;
        }
        Directory.CreateDirectory(outputDir);

        // In einem Temp-Verzeichnis bauen (wie der Viewer) und nur das fertige ZIP
        // nach outputDir kopieren. So bleiben catalog.json / _assets / _merged NICHT
        // im Zielordner liegen — dort landet ausschließlich die .zip. File.Copy statt
        // -Move ist laufwerksübergreifend robust (Temp auf C:, Ziel oft auf D:); das
        // Temp räumt der finally-Block weg.
        var tempRoot = Path.Combine(Path.GetTempPath(), "MdmToolingCli", "Export-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var result = await new GtcBuildService().BuildAsync(asm, mapping, paths, tempRoot, specificNumber);

            Console.WriteLine($"Status         : {result.Status}");
            if (result.Ok && result.ZipPath is not null && File.Exists(result.ZipPath))
            {
                var target = Path.Combine(outputDir, Path.GetFileName(result.ZipPath));
                File.Copy(result.ZipPath, target, overwrite: true);
                Console.WriteLine($"ZIP            : {target}");

                // --go2cam: GO2cam zur Konvertierung anstoßen (wie der Viewer-Button).
                // Das ZIP liegt jetzt in outputDir — das muss GO2cams Transfer-Verzeichnis
                // (ZZPDMGTC, typisch D:\temp\gtc) sein, sonst findet GO2cam es nicht.
                if (signalGo2Cam)
                {
                    var (ok, message) = Go2CamSignal.RaiseAndConvert();
                    Console.WriteLine($"GO2cam         : {message}");
                    if (!ok)
                    {
                        // ZIP wurde erzeugt, aber die GO2cam-Übergabe schlug fehl
                        // (z.B. GO2cam läuft nicht). Eigener Exit-Code 3, damit
                        // Skripte den Teilerfolg vom Voll-Erfolg unterscheiden können.
                        Console.Error.WriteLine(
                            "GO2cam wurde nicht angestoßen — ZIP liegt im Zielverzeichnis. " +
                            "GO2cam starten und Export erneut mit --go2cam ausführen.");
                        return 3;
                    }
                }
                return 0;
            }

            Console.Error.WriteLine("GTC-Build fehlgeschlagen — kein ZIP erzeugt.");
            return 2;
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
            catch { /* Temp-Aufräumen best-effort */ }
        }
    }

    private static MdmDbContext NewContext(string cs)
    {
        var opt = new DbContextOptionsBuilder<MdmDbContext>()
            .UseSqlServer(cs, o => o.UseCompatibilityLevel(120))
            .Options;
        return new MdmDbContext(opt);
    }
}
