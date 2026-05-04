using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MdmTooling.Viewer;

public partial class App : Application
{
    /// User-spezifischer Mutex/Pipe-Name — verhindert dass zwei Viewer-Instanzen
    /// für denselben User parallel laufen, ABER zwei verschiedene User auf
    /// derselben Maschine sich nicht in die Quere kommen (Terminal-Server).
    private static readonly string InstanceKey =
        "MdmToolingViewer.SingleInstance." + WindowsIdentity.GetCurrent().User?.Value;
    private static readonly string PipeName =
        "MdmToolingViewer.Args." + WindowsIdentity.GetCurrent().User?.Value;

    private Mutex? _instanceMutex;
    private MainWindow? _mainWindow;
    private CancellationTokenSource? _pipeCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

        // Fluent.Ribbon-Theme: hellblau (Office-Look). ControlzEx-ThemeManager
        // wendet das Theme global auf alle Fluent-Controls an.
        try
        {
            ControlzEx.Theming.ThemeManager.Current.ChangeTheme(this, "Light.Blue");
        }
        catch
        {
            // Theme nicht verfügbar — Fallback auf Default-Style.
        }

        var cliArgs = ParseArgs(e.Args);

        // Single-Instance-Check via Named Mutex.
        _instanceMutex = new Mutex(initiallyOwned: false, name: InstanceKey, out _);
        bool acquired = false;
        try { acquired = _instanceMutex.WaitOne(TimeSpan.Zero, exitContext: false); }
        catch (AbandonedMutexException) { acquired = true; } // alte Instanz abgeschmiert → wir übernehmen

        if (!acquired)
        {
            // Andere Instanz läuft bereits — Args via NamedPipe schicken und sich beenden.
            TrySendArgsToRunningInstance(cliArgs);
            Shutdown(0);
            return;
        }

        base.OnStartup(e);

        _mainWindow = new MainWindow();
        MainWindow = _mainWindow;

        // Initiale Args SYNCHRON anwenden BEVOR Show() — damit OnLoaded den
        // richtigen Workspace ("cam") sieht und die HelixViewports der CAM-Liste
        // korrekt initialisiert. Ohne diesen Schritt rendert der Helix-Viewport
        // erst nach einem Browser→CAM-Wechsel.
        if (cliArgs.MdmId is { } mdmIdInit && _mainWindow.DataContext is ViewModels.MainVm vmInit)
            vmInit.EnableCamListMode(mdmIdInit);

        _mainWindow.Show();

        // Async DB-Load NACH Show — Helix ist jetzt initialisiert, Daten können
        // einlaufen ohne den ersten Render-Pass zu blockieren.
        if (cliArgs.MdmId is { } _ && _mainWindow.DataContext is ViewModels.MainVm vmLoad)
            _ = vmLoad.RefreshCamListAsync();

        // NamedPipe-Server: empfängt Args von späteren Instanzen.
        _pipeCts = new CancellationTokenSource();
        _ = Task.Run(() => RunPipeServerLoopAsync(_pipeCts.Token));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        try { _instanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private async Task RunPipeServerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server);
                var line = await reader.ReadToEndAsync(ct);
                if (string.IsNullOrWhiteSpace(line)) continue;

                var args = ParseArgs(line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (_mainWindow is null) return;
                    // Fenster nach vorne holen.
                    if (_mainWindow.WindowState == WindowState.Minimized)
                        _mainWindow.WindowState = WindowState.Normal;
                    _mainWindow.Activate();
                    _mainWindow.Topmost = true;
                    _mainWindow.Topmost = false;
                    _mainWindow.Focus();

                    if (args.MdmId is { } mdmId && _mainWindow.DataContext is ViewModels.MainVm vm)
                        await vm.ApplyMdmIdAsync(mdmId);
                });
            }
            catch (OperationCanceledException) { break; }
            catch { /* Pipe-Fehler → loop weiter probieren */ await Task.Delay(200, CancellationToken.None); }
        }
    }

    private static void TrySendArgsToRunningInstance(CliArgs args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeout: 1000);
            using var writer = new StreamWriter(client);
            writer.Write(args.ToCommandLine());
            writer.Flush();
        }
        catch
        {
            // Pipe nicht erreichbar (Race / abgestürzte Vorinstanz):
            // freundlich informieren statt still scheitern.
            MessageBox.Show(
                "Eine andere Viewer-Instanz blockiert den Start, antwortet aber nicht.\n" +
                "Bitte die laufende Instanz manuell schließen oder Task-Manager nutzen.",
                "Single-Instance konnte nicht aktiviert werden",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed record CliArgs(int? MdmId)
    {
        public string ToCommandLine() => MdmId is { } n ? $"--mdm-id {n}" : "";
    }

    private static CliArgs ParseArgs(IReadOnlyList<string> args)
    {
        int? mdmId = null;
        for (int i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], "--mdm-id", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Count
                && int.TryParse(args[i + 1], out var n))
            {
                mdmId = n;
                i++;
            }
        }
        return new CliArgs(mdmId);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n{e.Exception.StackTrace}",
            "Unbehandelte UI-Ausnahme",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            MessageBox.Show(
                $"{ex.GetType().Name}: {ex.Message}\n\n{ex.StackTrace}",
                "Unbehandelte Ausnahme",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
    }
}
