using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MdmTooling.Core.Config;

/// Die fixen Tooling-Verzeichnisse, abgeleitet aus dem MDM-Datenstamm
/// (NET_PATH). Geteilt zwischen Viewer und CLI — eine Quelle, keine
/// Duplizierung der Pfad-Konvention.
public sealed record MdmToolingPaths(
    string ToolingRoot,
    string AssembliesDir,
    string PartsDir,
    string StepDir,
    string PictureDir,
    string DrawingDir,
    string PropertyMapping);

/// Zero-config MDM-Umgebung: liest NET_PATH aus der Registry (Quelle der
/// Wahrheit, gesetzt vom Delphi-MdmManager) und leitet daraus den festen
/// Tooling-Verzeichnisbaum ab. Genutzt von Viewer (AppPaths) UND CLI.
public static class MdmEnvironment
{
    private const string MdmKeyPath = @"SOFTWARE\MDM";

    /// Liest <c>HKLM\SOFTWARE\MDM\NET_PATH</c> (z.B. <c>D:\MDM\MDM_Data</c>).
    /// KEY_WOW64_64KEY-Read läuft auch in 32-bit-Hosts auf 64-bit-Systemen.
    /// <c>null</c> wenn der Schlüssel fehlt oder leer ist.
    [SupportedOSPlatform("windows")]
    public static string? ReadNetPath()
    {
        try
        {
            using var key = RegistryKey
                .OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                .OpenSubKey(MdmKeyPath, writable: false);
            if (key is null) return null;

            var value = key.GetValue("NET_PATH") as string;
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.TrimEnd('\\', '/');
        }
        catch
        {
            return null;
        }
    }

    /// Pfad zur <c>MdmConfig.xml</c> (Connection-String-Quelle) unter NET_PATH.
    public static string MdmConfigXmlPath(string mdmDataRoot)
        => Path.Combine(mdmDataRoot, "MdmConfig.xml");

    /// Leitet die festen Tooling-Verzeichnisse aus dem MDM-Datenstamm ab.
    /// DrawingDir = DXF-Bibliothek (DXF_lib), NICHT "MdmDraw" (das enthält
    /// proprietäre .MdmDrw). PropertyMapping = Tooling\property_mapping.json
    /// (der Ort, den die produktive App liest).
    public static MdmToolingPaths ResolveToolingPaths(string mdmDataRoot)
    {
        var tooling = Path.Combine(mdmDataRoot, "Tooling");
        return new MdmToolingPaths(
            ToolingRoot:     tooling,
            AssembliesDir:   Path.Combine(tooling, "Assemblies"),
            PartsDir:        Path.Combine(tooling, "MdmPart"),
            StepDir:         Path.Combine(tooling, "Step"),
            PictureDir:      Path.Combine(tooling, "MdmBitmaps"),
            DrawingDir:      Path.Combine(tooling, "DXF_lib"),
            PropertyMapping: Path.Combine(tooling, "property_mapping.json"));
    }
}
