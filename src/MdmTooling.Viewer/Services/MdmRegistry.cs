using Microsoft.Win32;

namespace MdmTooling.Viewer.Services;

/// Liest MDM-spezifische Registry-Einträge. Quelle der Wahrheit fuer die
/// Pfad-Konfiguration der MDM-Suite — entspricht dem, was MdmManager (Delphi)
/// in <c>HKLM\SOFTWARE\MDM</c> hinterlegt.
public static class MdmRegistry
{
    /// Liest den NET_PATH-Eintrag (Wurzel der MDM-Datenfreigabe, typisch
    /// <c>D:\MDM\MDM_Data\</c>). Delegiert an die geteilte Implementierung in
    /// <see cref="MdmTooling.Core.Config.MdmEnvironment"/> — eine Quelle für
    /// Viewer UND CLI, keine Duplizierung.
    public static string? ReadNetPath()
        => MdmTooling.Core.Config.MdmEnvironment.ReadNetPath();

    // ---- GO2cam-Interop (HKCU) -------------------------------------------
    // Registry-Belegung laut GO2cam-Config (REGISTRY-Keys PDMWND/GO2CAMWND):
    //   PDMWND    = Software\MDM\mdmToolWnd  → MDM schreibt hier sein HWND
    //   GO2CAMWND = Software\MDM\Go2CAMWnd   → GO2cam schreibt sein HWND
    //                                          (existiert nur waehrend GO2cam laeuft)
    // Handle wird als REG_DWORD geschrieben; beim Lesen tolerant (DWORD ODER String).
    public const string Go2CamSubKey   = @"Software\MDM";
    public const string PdmWndValue    = "mdmToolWnd";
    public const string Go2CamWndValue = "Go2CAMWnd";

    /// Schreibt einen DWORD-Wert unter HKCU\<paramref name="subKey"/>. Wird fuer
    /// das eigene Fenster-Handle (PDMWND) genutzt, damit GO2cam MDM erreichen kann.
    /// Best-effort — Fehler werden geschluckt (Interop ist optional).
    public static void WriteHkcuDword(string subKey, string valueName, int value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
            key?.SetValue(valueName, value, RegistryValueKind.DWord);
        }
        catch
        {
            // ignore — GO2cam-Interop ist optional, kein harter Fehler.
        }
    }

    /// Liest ein Fenster-Handle aus HKCU\<paramref name="subKey"/>. Tolerant
    /// gegen das tatsaechliche Format: erst REG_DWORD, sonst Wert als String
    /// parsen. <c>null</c> wenn Schluessel/Wert fehlt (z.B. GO2cam laeuft nicht).
    public static int? ReadHkcuHandle(string subKey, string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
            var raw = key?.GetValue(valueName);
            if (raw is null) return null;
            if (raw is int i) return i;
            if (raw is long l) return unchecked((int)l);
            if (int.TryParse(raw.ToString(), out var parsed)) return parsed;
            return null;
        }
        catch
        {
            return null;
        }
    }
}
