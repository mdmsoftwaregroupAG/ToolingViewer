using System.IO;
using System.Text.Json;
using System.Windows;

namespace MdmTooling.Viewer.Behaviors;

/// Attached behavior: persistiert Position + Groesse + Maximized-Status eines
/// <see cref="Window"/> zwischen App-Sessions.
///
/// XAML:
///     &lt;Window b:WindowStatePersistence.Key="main" .../&gt;
///
/// Speicherort: <c>%LOCALAPPDATA%\MdmToolingViewer\window-state-{key}.json</c>.
/// Wird beim <see cref="Window.Closing"/>-Event geschrieben, beim
/// <see cref="Window.SourceInitialized"/>-Event gelesen (nicht
/// <c>Loaded</c> — der laeuft nach dem ersten Layout-Pass, da hat WPF die
/// Default-Position schon angewendet und Restore wuerde flackern).
///
/// Maximierte Fenster speichern die <c>RestoreBounds</c> — beim Unmax nach
/// Restart sind Position + Groesse damit sinnvoll.
public static class WindowStatePersistence
{
    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.RegisterAttached(
            "Key",
            typeof(string),
            typeof(WindowStatePersistence),
            new PropertyMetadata(null, OnKeyChanged));

    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window) return;
        if (e.NewValue is not string key || string.IsNullOrEmpty(key)) return;

        window.SourceInitialized += (_, _) => Restore(window, key);
        window.Closing           += (_, _) => Save(window, key);
    }

    private static string GetStateFilePath(string key)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MdmToolingViewer");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"window-state-{key}.json");
    }

    private sealed record State(
        double Left,
        double Top,
        double Width,
        double Height,
        bool Maximized);

    private static void Save(Window window, string key)
    {
        try
        {
            // Wenn maximiert: RestoreBounds (Un-Max-Position) speichern, damit das
            // Fenster nach Restart + Wiederherstellen sinnvolle Werte hat.
            var bounds = window.WindowState == WindowState.Maximized
                ? window.RestoreBounds
                : new Rect(window.Left, window.Top, window.Width, window.Height);

            var state = new State(
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                window.WindowState == WindowState.Maximized);

            File.WriteAllText(
                GetStateFilePath(key),
                JsonSerializer.Serialize(state));
        }
        catch { /* Persistenz ist best-effort, nie blockierend */ }
    }

    private static void Restore(Window window, string key)
    {
        try
        {
            var path = GetStateFilePath(key);
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            var state = JsonSerializer.Deserialize<State>(json);
            if (state is null) return;

            // Off-Screen-Schutz: wenn das Fenster komplett ausserhalb aller
            // VirtualScreens liegt (Monitor abgesteckt), Defaults verwenden.
            var virt = new Rect(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);
            var rect = new Rect(state.Left, state.Top, state.Width, state.Height);
            if (!virt.IntersectsWith(rect)) return;

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left   = state.Left;
            window.Top    = state.Top;
            window.Width  = state.Width;
            window.Height = state.Height;
            if (state.Maximized) window.WindowState = WindowState.Maximized;
        }
        catch { /* korrupt / nicht lesbar -> ignore, App startet mit XAML-Defaults */ }
    }
}
