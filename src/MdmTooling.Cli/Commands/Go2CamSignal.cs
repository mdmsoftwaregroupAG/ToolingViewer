using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MdmTooling.Cli.Commands;

/// GO2cam-Übergabe für die CLI — identische Mechanik wie der "Export GO2cam"-
/// Button im Viewer (siehe Viewer Go2CamInterop / MdmRegistry):
///   * GO2cam-Fenster-Handle aus  HKCU\Software\MDM\Go2CAMWnd  lesen
///     (GO2cam schreibt es dort hin; existiert nur, solange GO2cam läuft)
///   * per RegisterWindowMessage("GO2ToolPDM") registrierte System-Message
///     mit SendMessage(hWnd, msg, wParam, 0) senden:
///       wParam = 1 → GO2cam in den Vordergrund holen UND Konvertierung starten
///
/// Voraussetzung: das GTC-ZIP muss bereits im GO2cam-Transfer-Verzeichnis
/// (ZZPDMGTC) liegen — bei der CLI ist das das --output-Verzeichnis.
[SupportedOSPlatform("windows")]
public static class Go2CamSignal
{
    private const string SharedMessageName = "GO2ToolPDM";
    private const string Go2CamSubKey      = @"Software\MDM";
    private const string Go2CamWndValue    = "Go2CAMWnd";

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// Holt GO2cam in den Vordergrund und stößt die GTC-Konvertierung an.
    /// Liefert (Success, Message) — Success=false z.B. wenn GO2cam nicht läuft
    /// (kein Go2CAMWnd-Handle in der Registry).
    public static (bool Success, string Message) RaiseAndConvert()
    {
        var wnd = ReadGo2CamHandle();
        if (wnd is not { } w || w == 0)
            return (false, "GO2cam läuft nicht (kein Handle in HKCU\\Software\\MDM\\Go2CAMWnd).");

        try
        {
            var msg = RegisterWindowMessage(SharedMessageName);
            if (msg == 0)
                return (false, "RegisterWindowMessage fehlgeschlagen (Win32-Fehler).");

            SendMessage(new IntPtr(w), msg, new IntPtr(1), IntPtr.Zero);
            return (true, "Konvertierung an GO2cam gesendet.");
        }
        catch (Exception ex)
        {
            return (false, $"Interop-Fehler: {ex.Message}");
        }
    }

    /// Liest das GO2cam-Fenster-Handle aus HKCU. Tolerant gegen DWORD oder String.
    /// <c>null</c> wenn Schlüssel/Wert fehlt (GO2cam läuft nicht).
    private static int? ReadGo2CamHandle()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Go2CamSubKey, writable: false);
            var raw = key?.GetValue(Go2CamWndValue);
            return raw switch
            {
                null     => null,
                int i    => i,
                long l   => unchecked((int)l),
                _        => int.TryParse(raw.ToString(), out var p) ? p : null,
            };
        }
        catch
        {
            return null;
        }
    }
}
