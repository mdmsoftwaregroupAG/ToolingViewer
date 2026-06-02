using System;
using System.Windows.Interop;
using Fluent;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer;

public partial class MainWindow : RibbonWindow
{
    public MainWindow()
    {
        InitializeComponent();

        // GO2cam-Interop: eigenes Fenster-Handle in den PDMWND-Registry-Eintrag
        // (HKCU\Software\MDM\mdmToolWnd) schreiben, sobald das HWND existiert.
        // GO2cam liest hier, um MDM Nachrichten senden zu koennen (Rueckkanal).
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
                MdmRegistry.WriteHkcuDword(MdmRegistry.Go2CamSubKey, MdmRegistry.PdmWndValue, (int)h);
        };
    }
}
