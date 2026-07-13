using System.Text;

namespace MdmTooling.Cli;

/// Tee-Logging für die CLI: schreibt ALLE Konsolenausgaben (stdout + stderr)
/// zusätzlich in eine Logdatei und protokolliert unbehandelte Ausnahmen mit
/// vollem Stacktrace. Nötig, weil die CLI aus anderer Software heraus gestartet
/// wird und das Konsolenfenster beim Prozessende sofort schließt — die Fehler
/// blitzen nur kurz auf und sind dann weg. Mit dem Datei-Log ist jeder Lauf
/// nachvollziehbar.
internal static class RunLog
{
    /// Obergrenze pro Logdatei. Läuft die Tagesdatei darüber, wird sie einmalig
    /// zur .1-Sicherung rotiert und frisch begonnen (⇒ max. ~2×5 MB pro Tag).
    private const long MaxBytes = 5L * 1024 * 1024; // 5 MB

    /// Aufbewahrung: Tageslogs älter als so viele Tage werden beim Start gelöscht,
    /// damit die Platte über die Zeit nicht durch alte Dateien vollläuft.
    private const int RetentionDays = 30;

    private static StreamWriter? _file;

    /// Pfad der aktuell geschriebenen Logdatei (null, wenn kein Log angelegt
    /// werden konnte, z.B. fehlendes Schreibrecht).
    public static string? LogPath { get; private set; }

    /// Richtet das Tee-Logging ein: Console.Out/Error werden so umgeleitet, dass
    /// jede Ausgabe zusätzlich in die Logdatei geht. Best-effort — schlägt das
    /// Anlegen fehl, läuft die CLI ohne Datei-Log normal weiter.
    public static void Init()
    {
        try
        {
            var dir = LogDir();
            Directory.CreateDirectory(dir);
            // Eine Datei pro Tag; jeder Aufruf wird angehängt (append).
            var path = Path.Combine(dir, $"cli-{DateTime.Now:yyyyMMdd}.log");

            // Vor dem Öffnen: 5-MB-Grenze prüfen (ggf. rotieren) und alte Logs
            // aufräumen. Best-effort — schlägt eins fehl, läuft das Logging weiter.
            RollIfTooBig(path);
            PruneOldLogs(dir);

            _file = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
            LogPath = path;

            // stdout/stderr auf Datei + Original spiegeln.
            Console.SetOut(new TeeWriter(Console.Out, _file));
            Console.SetError(new TeeWriter(Console.Error, _file));

            _file.WriteLine();
            _file.WriteLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} — PID {Environment.ProcessId} =====");
            _file.WriteLine($"Cmd : {Environment.CommandLine}");
            _file.WriteLine($"Cwd : {Directory.GetCurrentDirectory()}");
        }
        catch
        {
            // Kein Schreibrecht o.ä. — ohne Datei-Log weiterlaufen.
            _file = null;
            LogPath = null;
        }
    }

    /// Protokolliert eine unbehandelte Ausnahme mit vollem Stacktrace. Geht über
    /// Console.Error (also auch in die Logdatei).
    public static void Exception(Exception ex)
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine("[FEHLER] Unbehandelte Ausnahme:");
        Console.Error.WriteLine(ex.ToString());
    }

    /// Schreibt eine Abschlusszeile mit Exit-Code in die Logdatei.
    public static void Footer(int exitCode)
    {
        try { _file?.WriteLine($"----- Ende, Exit-Code {exitCode} -----"); }
        catch { /* best-effort */ }
    }

    /// Rotiert die Logdatei, wenn sie die 5-MB-Grenze erreicht hat: die aktuelle
    /// Datei wird zur einmaligen .1-Sicherung (eine ältere .1 wird überschrieben),
    /// danach beginnt der Aufruf mit einer frischen Datei. Da die CLI je Aufruf nur
    /// wenige Zeilen schreibt, genügt die Prüfung beim Start.
    private static void RollIfTooBig(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length < MaxBytes) return;

            var backup = Path.ChangeExtension(path, ".1.log"); // cli-<datum>.1.log
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(path, backup);
        }
        catch
        {
            // Rotation fehlgeschlagen (z.B. Datei gesperrt) — im Zweifel weiter
            // anhängen, lieber ein zu großes Log als gar keins.
        }
    }

    /// Löscht Tageslogs (inkl. .1-Sicherungen), die älter als <see cref="RetentionDays"/>
    /// sind — verhindert, dass sich die Logs über Monate unbegrenzt ansammeln.
    private static void PruneOldLogs(string dir)
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            foreach (var f in Directory.EnumerateFiles(dir, "cli-*.log"))
            {
                try { if (File.GetLastWriteTime(f) < cutoff) File.Delete(f); }
                catch { /* einzelne Datei überspringen */ }
            }
        }
        catch
        {
            // Verzeichnis nicht lesbar o.ä. — best-effort.
        }
    }

    private static string LogDir()
    {
        // %LOCALAPPDATA%\MdmTooling\logs — immer beschreibbar, unabhängig davon,
        // wo die EXE installiert ist (z.B. Program Files = schreibgeschützt).
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "MdmTooling", "logs");
    }
}

/// TextWriter, der jede Ausgabe an zwei Ziele weiterreicht (Konsole + Datei).
internal sealed class TeeWriter(TextWriter primary, TextWriter secondary) : TextWriter
{
    public override Encoding Encoding => primary.Encoding;

    public override void Write(char value)
    {
        primary.Write(value);
        secondary.Write(value);
    }

    public override void Write(string? value)
    {
        primary.Write(value);
        secondary.Write(value);
    }

    public override void WriteLine(string? value)
    {
        primary.WriteLine(value);
        secondary.WriteLine(value);
    }

    public override void Flush()
    {
        primary.Flush();
        secondary.Flush();
    }
}
