using System.Runtime.InteropServices;

namespace MdmTooling.Viewer.Services;

/// Win32-Interop zum Original Delphi-MDM-Programm. Sendet eine
/// Custom-Message an das laufende MDM-Hauptfenster, sodass der User
/// von unserer Viewer-App heraus z.B. eine Werkstueck-Karte direkt im
/// MDM oeffnen kann.
///
/// Konvention (uebernommen aus Mdm.Interfaces.Infrastructure.MessageService):
///   Window-Klasse = "TMcPdmForm" (Delphi-Form-Class-Name)
///   Custom-Message = WM_USER + 3 = 0x0403
///   wParam = MDM-ID (Werkstueck-MainCardNumber bzw. Komponenten-ID)
///   lParam = 123456 fuer Edit-Modus, sonst 0 (Read-Only / Default)
///
/// Wenn das MDM-Fenster nicht laeuft, gibt der Aufruf <c>false</c> zurueck —
/// keine Exception. Der Caller zeigt dem User dann eine sinnvolle Meldung.
public static class MdmInteropService
{
    private const string MdmWindowClassName = "TMcPdmForm";
    private const int    WM_USER            = 0x0400;
    private const uint   CustomMessage      = WM_USER + 3;
    private static readonly IntPtr EditModeLParam   = new(123456);
    private static readonly IntPtr ViewModeLParam   = IntPtr.Zero;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// Sendet die "Open"-Message an das MDM-Hauptfenster. Liefert
    /// <see cref="OpenInMdmResult"/> mit Erfolgs-Status + Fehlertext.
    public static OpenInMdmResult OpenInMdm(int mdmId, bool editMode = false)
    {
        try
        {
            var hWnd = FindWindow(MdmWindowClassName, null);
            if (hWnd == IntPtr.Zero)
                return new OpenInMdmResult(false,
                    $"MDM-Hauptfenster (Klasse '{MdmWindowClassName}') nicht gefunden — laeuft das MDM-Programm?");

            var ok = PostMessage(hWnd, CustomMessage,
                                 new IntPtr(mdmId),
                                 editMode ? EditModeLParam : ViewModeLParam);
            return ok
                ? new OpenInMdmResult(true, $"MDM-ID {mdmId} an MDM gesendet.")
                : new OpenInMdmResult(false, "PostMessage fehlgeschlagen (Win32-Fehler).");
        }
        catch (Exception ex)
        {
            return new OpenInMdmResult(false, $"Interop-Fehler: {ex.Message}");
        }
    }
}

public readonly record struct OpenInMdmResult(bool Success, string Message);
