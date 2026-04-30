using Microsoft.Win32;

namespace MdmTooling.Viewer.Services;

/// Liest MDM-spezifische Registry-Einträge. Quelle der Wahrheit fuer die
/// Pfad-Konfiguration der MDM-Suite — entspricht dem, was MdmManager (Delphi)
/// in <c>HKLM\SOFTWARE\MDM</c> hinterlegt.
public static class MdmRegistry
{
    private const string MdmKeyPath = @"SOFTWARE\MDM";

    /// Liest den NET_PATH-Eintrag (Wurzel der MDM-Datenfreigabe, typisch
    /// <c>D:\MDM\MDM_Data\</c>). Gibt <c>null</c> zurueck wenn der Schluessel
    /// nicht existiert oder leer ist. KEY_WOW64_64KEY-Read laeuft auch in
    /// 32-bit-Hosts auf 64-bit-Systemen sauber.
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
}
