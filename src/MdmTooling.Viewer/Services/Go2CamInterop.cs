using System.Runtime.InteropServices;

namespace MdmTooling.Viewer.Services;

/// Win32-Interop zum GO2cam-CAM-Programm. GO2cam und MDM teilen sich eine
/// per <c>RegisterWindowMessage("GO2ToolPDM")</c> registrierte System-Message.
/// MDM exportiert die GTC-ZIPs ins Transfer-Verzeichnis und stoesst GO2cam per
/// <c>SendMessage(go2camWnd, msg, wParam, 0)</c> an:
///   wParam = 1 → GO2cam in den Vordergrund holen UND Konvertierung starten
///   wParam = 0 → GO2cam nur in den Vordergrund holen
///
/// Das GO2cam-Fenster-Handle kommt aus der Registry (siehe
/// <see cref="MdmRegistry.ReadHkcuHandle"/>); ist es nicht vorhanden, laeuft
/// GO2cam nicht und der Caller zeigt einen Hinweis.
public static class Go2CamInterop
{
    private const string SharedMessageName = "GO2ToolPDM";

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// Holt GO2cam in den Vordergrund und startet die GTC-Konvertierung
    /// (wParam=1). <paramref name="go2camWnd"/> stammt aus dem GO2CAMWND-
    /// Registry-Eintrag.
    public static Go2CamSignalResult RaiseAndConvert(IntPtr go2camWnd) =>
        Send(go2camWnd, convert: true);

    /// Holt GO2cam nur in den Vordergrund (wParam=0), ohne Konvertierung.
    public static Go2CamSignalResult Raise(IntPtr go2camWnd) =>
        Send(go2camWnd, convert: false);

    private static Go2CamSignalResult Send(IntPtr go2camWnd, bool convert)
    {
        try
        {
            if (go2camWnd == IntPtr.Zero)
                return new Go2CamSignalResult(false, "Kein GO2cam-Fenster-Handle — laeuft GO2cam?");

            var msg = RegisterWindowMessage(SharedMessageName);
            if (msg == 0)
                return new Go2CamSignalResult(false, "RegisterWindowMessage fehlgeschlagen (Win32-Fehler).");

            SendMessage(go2camWnd, msg, new IntPtr(convert ? 1 : 0), IntPtr.Zero);
            return new Go2CamSignalResult(true,
                convert ? "Konvertierung an GO2cam gesendet." : "GO2cam in den Vordergrund geholt.");
        }
        catch (Exception ex)
        {
            return new Go2CamSignalResult(false, $"Interop-Fehler: {ex.Message}");
        }
    }
}

public readonly record struct Go2CamSignalResult(bool Success, string Message);
