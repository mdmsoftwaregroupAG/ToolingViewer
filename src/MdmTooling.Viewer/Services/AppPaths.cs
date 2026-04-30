using System.IO;
using Microsoft.Extensions.Configuration;

namespace MdmTooling.Viewer.Services;

public class AppPaths
{
    public string ConnectionString { get; set; } = "";

    /// Root of the MDM data tree, e.g. "D:\MDM\MDM_Data".
    /// All Tooling subfolders (Assemblies, MdmPart, Step, …) are derived from this.
    public string MdmDataRoot { get; set; } = "";

    // Derived paths — auto-filled from MdmDataRoot when blank in config.
    // Setting them explicitly in config still overrides the derived value.
    public string ToolingRoot { get; set; } = "";
    public string AssembliesDir { get; set; } = "";
    public string PartsDir { get; set; } = "";
    public string StepDir { get; set; } = "";
    public string PictureDir { get; set; } = "";
    public string DrawingDir { get; set; } = "";

    public string GtcDllDir { get; set; } = "";
    public string PlibRegistry { get; set; } = "";
    public string PropertyMapping { get; set; } = "";

    /// <summary>
    /// Lade-Strategie (zero-config-first):
    ///   1. <c>HKLM\SOFTWARE\MDM\NET_PATH</c> aus der Registry — definiert MdmDataRoot.
    ///   2. <c>{NET_PATH}\MdmConfig.xml</c> — liefert ConnectionString (XOR-decrypt).
    ///   3. Optional: <c>appsettings.json</c> als Override (Env-Var, EXE-Folder, Dev-Fallback).
    ///   4. <see cref="ApplyDefaults"/> fuellt alle restlichen Pfade aus MdmDataRoot.
    ///
    /// In der Regel-Installation reicht Schritt 1+2+4 — kein appsettings.json noetig.
    /// </summary>
    public static AppPaths Load()
    {
        var p = new AppPaths();

        // 1+2: Registry + MdmConfig.xml
        var netPath = MdmRegistry.ReadNetPath();
        if (!string.IsNullOrEmpty(netPath))
        {
            p.MdmDataRoot = netPath;
            var mdmConfig = Path.Combine(netPath, "MdmConfig.xml");
            try
            {
                if (File.Exists(mdmConfig))
                    p.ConnectionString = MdmConfigReader.BuildConnectionString(mdmConfig);
            }
            catch
            {
                // MdmConfig.xml korrupt / unlesbar — wird durch optionales JSON unten
                // ggf. ueberschrieben, sonst spaeter beim DB-Connect ein klarer Fehler.
            }
        }

        // 3: JSON-Fallback — fuellt nur Felder, die Registry+XML nicht geliefert haben.
        // Auf einer korrekt installierten MDM-Maschine wird das nicht gebraucht;
        // dient nur dem Dev-Setup ohne Registry/MdmConfig.xml.
        var configPath = ResolveConfigPath();
        if (configPath != null)
        {
            var builder = new ConfigurationBuilder().AddJsonFile(configPath, optional: false);
            var config = builder.Build();

            if (string.IsNullOrEmpty(p.ConnectionString))
            {
                var fromJson = config.GetConnectionString("Mdm");
                if (!string.IsNullOrWhiteSpace(fromJson)) p.ConnectionString = fromJson;
            }

            // Paths-Section nur binden wenn MdmDataRoot (Registry) leer war.
            // Ansonsten wuerde ein altes appsettings.json mit hardcoded Pfad
            // den Registry-Wert wieder ueberschreiben.
            if (string.IsNullOrEmpty(p.MdmDataRoot))
                config.GetSection("Paths").Bind(p);
        }

        p.ApplyDefaults();
        return p;
    }

    /// Fill any blank Tooling-subpath from the MdmDataRoot, and resolve
    /// relative paths against the EXE folder.
    public void ApplyDefaults()
    {
        if (!string.IsNullOrEmpty(MdmDataRoot))
        {
            var tooling = Path.Combine(MdmDataRoot, "Tooling");
            if (string.IsNullOrEmpty(ToolingRoot))   ToolingRoot   = tooling;
            if (string.IsNullOrEmpty(AssembliesDir)) AssembliesDir = Path.Combine(tooling, "Assemblies");
            if (string.IsNullOrEmpty(PartsDir))      PartsDir      = Path.Combine(tooling, "MdmPart");
            if (string.IsNullOrEmpty(StepDir))       StepDir       = Path.Combine(tooling, "Step");
            if (string.IsNullOrEmpty(PictureDir))    PictureDir    = Path.Combine(tooling, "MdmBitmaps");
            // DrawingDir = DXF-Bibliothek (nicht "MdmDraw" — das enthält proprietäre .MdmDrw).
            if (string.IsNullOrEmpty(DrawingDir))    DrawingDir    = Path.Combine(tooling, "DXF_lib");
        }

        var baseDir = AppContext.BaseDirectory;

        // PropertyMapping: bevorzugt unter Tooling/, sonst neben EXE.
        // Ungesetzt → Tooling-Default.  Relativ → relativ zur EXE.
        if (string.IsNullOrEmpty(PropertyMapping))
            PropertyMapping = ResolvePreferTooling("property_mapping.json", baseDir);
        else if (!Path.IsPathRooted(PropertyMapping))
            PropertyMapping = Path.Combine(baseDir, PropertyMapping);

        // PlibRegistry: bevorzugt unter Tooling/, sonst neben EXE.
        if (string.IsNullOrEmpty(PlibRegistry))
            PlibRegistry = ResolvePreferTooling("plib_property_registry.json", baseDir);
        else if (!Path.IsPathRooted(PlibRegistry))
            PlibRegistry = Path.Combine(baseDir, PlibRegistry);

        // GtcDllDir bleibt am EXE-Folder — der C++-DLL-Loader sucht via Windows-DLL-
        // Search-Path und das ist konsistent neben der EXE.
        if (string.IsNullOrEmpty(GtcDllDir))
            GtcDllDir = baseDir;
        else if (!Path.IsPathRooted(GtcDllDir))
            GtcDllDir = Path.Combine(baseDir, GtcDllDir);
    }

    /// Bevorzugt <c>{ToolingRoot}\fileName</c>. Wenn die Datei dort noch nicht
    /// existiert aber im EXE-Folder oder EXE/config gebundelt vorliegt, wird
    /// sie EINMALIG nach Tooling kopiert (Self-Seeding) — danach ist die
    /// Tooling-Kopie die Wahrheit. Faellt auf den EXE-Folder zurueck wenn
    /// Tooling-Verzeichnis nicht existiert oder beim Kopieren ein Fehler
    /// auftritt (z.B. Read-Only-Share).
    private string ResolvePreferTooling(string fileName, string baseDir)
    {
        if (string.IsNullOrEmpty(ToolingRoot) || !Directory.Exists(ToolingRoot))
            return Path.Combine(baseDir, fileName);

        var target = Path.Combine(ToolingRoot, fileName);
        if (File.Exists(target)) return target;

        // Self-Seeding: Datei aus EXE-Folder oder EXE\config nach Tooling kopieren.
        var seedCandidates = new[]
        {
            Path.Combine(baseDir, fileName),
            Path.Combine(baseDir, "config", fileName),
        };
        foreach (var seed in seedCandidates)
        {
            if (!File.Exists(seed)) continue;
            try
            {
                File.Copy(seed, target, overwrite: false);
                return target;
            }
            catch
            {
                // Schreibrecht fehlt → mit Source-Path arbeiten (Read-Only-Mode).
                return seed;
            }
        }

        // Weder in Tooling noch im EXE-Folder gefunden — Tooling-Pfad zurueck-
        // geben, dort wird die Datei spaeter angelegt (Mapping-Editor "Speichern").
        return target;
    }

    public static string? ResolveConfigPath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("MDMTOOLING_CONFIG");
        if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv)) return fromEnv;

        // Standard layout:  <exe-dir>\config\appsettings.json
        var inConfigFolder = Path.Combine(AppContext.BaseDirectory, "config", "appsettings.json");
        if (File.Exists(inConfigFolder)) return inConfigFolder;

        // Dev-fallback for when running directly from build output without copy.
        var devPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "config", "appsettings.json"));
        if (File.Exists(devPath)) return devPath;

        return null;
    }

    /// Default property_mapping.json location: <Tooling>\property_mapping.json
    /// (Fallback: <exe-dir>\config\property_mapping.json fuer Dev-Setup).
    public static string DefaultPropertyMappingPath()
    {
        var netPath = MdmRegistry.ReadNetPath();
        if (!string.IsNullOrEmpty(netPath))
        {
            var inTooling = Path.Combine(netPath, "Tooling", "property_mapping.json");
            if (File.Exists(inTooling)) return inTooling;
        }
        return Path.Combine(AppContext.BaseDirectory, "config", "property_mapping.json");
    }
}
