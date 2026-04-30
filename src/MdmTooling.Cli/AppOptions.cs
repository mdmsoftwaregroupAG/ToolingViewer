namespace MdmTooling.Cli;

public class AppOptions
{
    public string ConnectionString { get; set; } = "";
    public PathsOptions Paths { get; set; } = new();
}

public class PathsOptions
{
    public string MdmDataRoot { get; set; } = "";

    public string ToolingRoot { get; set; } = "";
    public string AssembliesDir { get; set; } = "";
    public string PartsDir { get; set; } = "";
    public string StepDir { get; set; } = "";
    public string PictureDir { get; set; } = "";
    public string DrawingDir { get; set; } = "";

    public string GtcDllDir { get; set; } = "";
    public string PlibRegistry { get; set; } = "";
    public string PropertyMapping { get; set; } = "";

    /// Auto-fill blank Tooling subfolders from MdmDataRoot, and resolve
    /// relative paths against the EXE folder.
    public void ApplyDefaults()
    {
        if (!string.IsNullOrEmpty(MdmDataRoot))
        {
            var tooling = System.IO.Path.Combine(MdmDataRoot, "Tooling");
            if (string.IsNullOrEmpty(ToolingRoot))   ToolingRoot   = tooling;
            if (string.IsNullOrEmpty(AssembliesDir)) AssembliesDir = System.IO.Path.Combine(tooling, "Assemblies");
            if (string.IsNullOrEmpty(PartsDir))      PartsDir      = System.IO.Path.Combine(tooling, "MdmPart");
            if (string.IsNullOrEmpty(StepDir))       StepDir       = System.IO.Path.Combine(tooling, "Step");
            if (string.IsNullOrEmpty(PictureDir))    PictureDir    = System.IO.Path.Combine(tooling, "MdmBitmaps");
            if (string.IsNullOrEmpty(DrawingDir))    DrawingDir    = System.IO.Path.Combine(tooling, "MdmDraw");
        }

        // Default-Strategie: alle GTC-bezogenen Pfade landen im EXE-Verzeichnis.
        // Leer im config → EXE-Verzeichnis. Relativ → relativ zur EXE auflösen.
        var baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(PropertyMapping) && !System.IO.Path.IsPathRooted(PropertyMapping))
            PropertyMapping = System.IO.Path.Combine(baseDir, PropertyMapping);

        if (string.IsNullOrEmpty(PlibRegistry))
            PlibRegistry = System.IO.Path.Combine(baseDir, "plib_property_registry.json");
        else if (!System.IO.Path.IsPathRooted(PlibRegistry))
            PlibRegistry = System.IO.Path.Combine(baseDir, PlibRegistry);

        if (string.IsNullOrEmpty(GtcDllDir))
            GtcDllDir = baseDir;
        else if (!System.IO.Path.IsPathRooted(GtcDllDir))
            GtcDllDir = System.IO.Path.Combine(baseDir, GtcDllDir);
    }
}
