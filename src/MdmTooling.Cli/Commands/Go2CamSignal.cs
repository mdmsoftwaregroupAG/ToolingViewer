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
/// WICHTIG (war die Ursache, dass die CLI-Übergabe nicht lief, der Viewer aber
/// schon): Der Viewer schreibt VOR dem Signal sein eigenes Fenster-Handle nach
/// HKCU\Software\MDM\mdmToolWnd (PDMWND) — den Rückkanal, über den GO2cam an MDM
/// zurückmeldet. Fehlt dieser gültige Eintrag, findet GO2cam als Rückkanal ein
/// totes Handle (Rest eines früheren Viewer-Laufs) und die Übergabe scheitert.
/// Eine Konsolen-App hat kein Fenster, deshalb legt die CLI hier ein unsichtbares
/// Message-Only-Window (HWND_MESSAGE) an und schreibt DESSEN Handle nach PDMWND —
/// exakt die Rolle, die im Viewer das Hauptfenster übernimmt.
///
/// Voraussetzung: das GTC-ZIP muss bereits im GO2cam-Transfer-Verzeichnis
/// (ZZPDMGTC) liegen — bei der CLI ist das das --output-Verzeichnis.
[SupportedOSPlatform("windows")]
public static class Go2CamSignal
{
    private const string SharedMessageName = "GO2ToolPDM";
    private const string Go2CamSubKey      = @"Software\MDM";
    private const string Go2CamWndValue    = "Go2CAMWnd";  // GO2cam → sein HWND
    private const string PdmWndValue       = "mdmToolWnd";  // MDM   → sein HWND (Rückkanal)

    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private const uint PM_REMOVE = 0x0001;

    // Delegate am Leben halten, solange das Fenster existiert (sonst räumt der GC
    // den Thunk weg und ein GO2cam-Callback würde in eine tote WndProc laufen).
    private static WndProc? _wndProcKeepAlive;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// Holt GO2cam in den Vordergrund und stößt die GTC-Konvertierung an.
    /// Liefert (Success, Message) — Success=false z.B. wenn GO2cam nicht läuft
    /// (kein Go2CAMWnd-Handle in der Registry).
    public static (bool Success, string Message) RaiseAndConvert()
    {
        // Prozess-Kontext protokollieren: läuft die CLI elevated (als Admin), das
        // Ziel-GO2cam aber nicht, blockiert Windows (UIPI) SendMessage lautlos —
        // dann kommt das Signal trotz gültiger Handles nicht an.
        Diag($"Prozess elevated (Admin): {IsElevated()}");

        var wnd = ReadGo2CamHandle();
        Diag($"Go2CAMWnd (GO2cam-Fenster) aus HKCU\\{Go2CamSubKey}\\{Go2CamWndValue}: {HandleText(wnd)}");
        if (wnd is not { } w || w == 0)
        {
            Diag("→ kein gültiges GO2cam-Handle → GO2cam läuft nicht. Abbruch vor dem Senden.");
            return (false, "GO2cam läuft nicht (kein Handle in HKCU\\Software\\MDM\\Go2CAMWnd).");
        }

        IntPtr myWnd = IntPtr.Zero;
        try
        {
            // Rückkanal für GO2cam bereitstellen (wie der Viewer): unsichtbares
            // Message-Only-Window anlegen und dessen Handle nach PDMWND schreiben.
            // Best-effort: klappt das Anlegen nicht, wird ohne gültiges PDMWND
            // gesendet (wie bisher) — kein harter Abbruch.
            myWnd = CreateMessageWindow();
            if (myWnd != IntPtr.Zero)
            {
                WritePdmWnd(myWnd);
                Diag($"Rückkanal-Fenster (Message-Only) erstellt und nach PDMWND " +
                     $"(HKCU\\{Go2CamSubKey}\\{PdmWndValue}) geschrieben: {HandleText((int)myWnd)}");
            }
            else
            {
                Diag("Rückkanal-Fenster konnte NICHT erstellt werden — sende ohne gültiges PDMWND " +
                     "(GO2cam könnte die Rückmeldung verlieren).");
            }

            var msg = RegisterWindowMessage(SharedMessageName);
            Diag($"RegisterWindowMessage(\"{SharedMessageName}\") = {msg}");
            if (msg == 0)
                return (false, "RegisterWindowMessage fehlgeschlagen (Win32-Fehler).");

            var rc = SendMessage(new IntPtr(w), msg, new IntPtr(1), IntPtr.Zero);
            var lastErr = Marshal.GetLastPInvokeError();
            Diag($"SendMessage(GO2cam={HandleText(w)}, msg={msg}, wParam=1) → Rückgabe={rc}, " +
                 $"Win32-LastError={lastErr}");
            if (lastErr == 5 /* ERROR_ACCESS_DENIED */)
                Diag("→ ACCESS_DENIED beim Senden: typisch UIPI — CLI läuft mit höheren Rechten " +
                     "als GO2cam. CLI in derselben (nicht-elevated) Rechtestufe wie GO2cam starten.");

            // Kurz die Nachrichtenschleife bedienen, damit GO2cam über den Rückkanal
            // (PDMWND) antworten kann, bevor die CLI das Fenster wieder abbaut.
            if (myWnd != IntPtr.Zero)
            {
                Diag("Bediene Nachrichtenschleife 3s für GO2cam-Rückmeldung …");
                PumpMessages(TimeSpan.FromSeconds(3));
            }

            Diag("Signal an GO2cam abgeschlossen.");
            return (true, "Konvertierung an GO2cam gesendet.");
        }
        catch (Exception ex)
        {
            Diag($"Interop-Ausnahme: {ex}");
            return (false, $"Interop-Fehler: {ex.Message}");
        }
        finally
        {
            if (myWnd != IntPtr.Zero)
            {
                try { DestroyWindow(myWnd); } catch { /* best-effort */ }
            }
        }
    }

    /// Diagnosezeile auf stderr — landet über das Tee-Logging (RunLog) auch in der
    /// Logdatei. Prefix macht die GO2cam-Schritte im Log leicht auffindbar.
    private static void Diag(string message) => Console.Error.WriteLine($"[go2cam] {message}");

    /// Handle als Dezimal + Hex (oder "—" bei null/0) für die Logausgabe.
    private static string HandleText(int? handle)
        => handle is not { } h || h == 0 ? "— (nicht gesetzt)" : $"{h} (0x{h:X})";

    /// True, wenn der Prozess in der Administratoren-Rolle läuft (Hinweis auf
    /// mögliche UIPI-Blockade beim SendMessage an ein nicht-elevated GO2cam).
    private static bool IsElevated()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(id);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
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

    /// Schreibt das eigene Fenster-Handle als REG_DWORD nach PDMWND
    /// (HKCU\Software\MDM\mdmToolWnd) — der Rückkanal, den GO2cam liest.
    private static void WritePdmWnd(IntPtr hwnd)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Go2CamSubKey, writable: true);
            // HWND passt garantiert in 32 Bit (Win32-Handle-Konvention) — wie im
            // Viewer als DWORD ablegen, damit GO2cam es unverändert liest.
            key?.SetValue(PdmWndValue, unchecked((int)hwnd), RegistryValueKind.DWord);
        }
        catch
        {
            // Kein Schreibrecht o.ä. — ohne Rückkanal weiter (best-effort).
        }
    }

    // ---- Message-Only-Window (Rückkanal-Fenster für GO2cam) ------------------

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    /// Legt ein unsichtbares Message-Only-Window (HWND_MESSAGE) an. Liefert
    /// IntPtr.Zero, wenn das nicht klappt (dann läuft die Übergabe ohne PDMWND).
    private static IntPtr CreateMessageWindow()
    {
        try
        {
            var hInstance = GetModuleHandle(null);
            // WndProc = DefWindowProc: wir müssen keine Antwort auswerten, nur ein
            // gültiges Fenster bereitstellen, an das GO2cam melden kann.
            _wndProcKeepAlive = DefWindowProc;

            var wc = new WNDCLASSEX
            {
                cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc   = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
                hInstance     = hInstance,
                lpszClassName = "MdmToolingCliMsgWnd",
            };
            RegisterClassEx(ref wc); // frischer Prozess je Aufruf → Klasse ist neu

            return CreateWindowEx(0, wc.lpszClassName, "MdmToolingCli", 0,
                0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, hInstance, IntPtr.Zero);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    /// Bedient die Thread-Nachrichtenschleife für die angegebene Dauer, damit ein
    /// GO2cam-Callback an das PDMWND-Fenster zugestellt werden kann.
    private static void PumpMessages(TimeSpan duration)
    {
        var end = Environment.TickCount64 + (long)duration.TotalMilliseconds;
        while (Environment.TickCount64 < end)
        {
            while (PeekMessage(out var m, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                TranslateMessage(ref m);
                DispatchMessage(ref m);
            }
            System.Threading.Thread.Sleep(15);
        }
    }
}
