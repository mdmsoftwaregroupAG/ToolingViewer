using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Runtime.InteropServices;
using MdmTooling.Cli;
using MdmTooling.Cli.Commands;

// Konsole auf UTF-8, damit Umlaute/Sonderzeichen in der Hilfe nicht zerschossen
// werden (Default-Codepage von cmd.exe mappt z.B. '—' falsch). Best-effort.
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* z.B. bei Redirect */ }

// Datei-Logging einrichten, BEVOR irgendetwas ausgegeben wird. Die CLI wird aus
// anderer Software gestartet und das Konsolenfenster schließt beim Prozessende
// sofort — ohne Log wären Fehler nicht nachvollziehbar. Ab hier landet jede
// Konsolenausgabe zusätzlich in %LOCALAPPDATA%\MdmTooling\logs\cli-<datum>.log.
RunLog.Init();

// Absolutes Sicherheitsnetz: auch Ausnahmen aus Hintergrund-Threads/Finalizern
// (die System.CommandLine NICHT abfängt) mit vollem Stacktrace protokollieren.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    if (e.ExceptionObject is Exception ex) RunLog.Exception(ex);
};

// ---------------------------------------------------------------------------
// Argument & Optionen
// ---------------------------------------------------------------------------
var idArg = new Argument<string>("manufact-id",
    "Manufact_ID der Baugruppe, die als GTC-Paket exportiert wird.\n" +
    "Exakt wie in der DB hinterlegt (inkl. Leerzeichen, Komma als Dezimaltrenner\n" +
    "und ';<Index>'-Suffix). In Anführungszeichen setzen, da Leerzeichen enthalten.\n" +
    "Beispiele:  \"ASM 615.301;1\"   \"ASM 122630 8,6;1\"");

var outDirOpt = new Option<string>("--output", () => Directory.GetCurrentDirectory(),
    "Zielverzeichnis für das fertige GTC-ZIP. Wird bei Bedarf angelegt.\n" +
    "Im Zielordner landet ausschließlich die .zip (catalog.json / _assets / _merged\n" +
    "werden in einem Temp-Verzeichnis gebaut und danach aufgeräumt).\n" +
    "Default: aktuelles Arbeitsverzeichnis.");
outDirOpt.AddAlias("-o");

var mdmOpOpt = new Option<int?>("--mdm-op",
    "MDM-Operationsnummer (MDM_OP_NO). Wird sie gesetzt, ermittelt die CLI aus\n" +
    "Tool_NcLists die CAM-/Maschinen-Werkzeugnummer (T_NO) dieser Baugruppe in der\n" +
    "OP und schreibt sie als GO2cam 'specific number' in den Katalog (im p21 als\n" +
    "ALIAS_IDENTIFICATION 'GO2SpecificNumber'). Ohne --mdm-op bleibt das Feld leer.\n" +
    "Kommt die Baugruppe in der OP mehrfach vor, wird die erste T_NO in CAM-\n" +
    "Reihenfolge verwendet (Hinweis in der Ausgabe).");
mdmOpOpt.AddAlias("--op");

var go2camOpt = new Option<bool>("--go2cam",
    "Nach dem Export GO2cam zur Konvertierung anstoßen (wie 'Export GO2cam' im Viewer).\n" +
    "Liest das GO2cam-Fensterhandle aus HKCU\\Software\\MDM\\Go2CAMWnd und sendet die\n" +
    "Konvertierungs-Message. Dafür MUSS --output GO2cams Transfer-Verzeichnis (ZZPDMGTC,\n" +
    "typisch D:\\temp\\gtc) sein. Läuft GO2cam nicht, bleibt das ZIP liegen (Hinweis, kein\n" +
    "Abbruch). Ohne --go2cam wird nur das ZIP geschrieben.");

// ---------------------------------------------------------------------------
// export-gtc
// ---------------------------------------------------------------------------
var exportGtc = new Command("export-gtc",
    "Baut das GTC-Paket (.zip) einer Baugruppe — identischer Build-Kern wie der Viewer.")
{
    idArg, outDirOpt, go2camOpt, mdmOpOpt,
};

// Langtext NICHT als Description setzen (die nutzt System.CommandLine auch in der
// Befehlsliste des Root-Help und würde die Tabelle fluten). Stattdessen unten als
// kommandospezifische Help-Sektion bei 'export-gtc -h' angehängt.
const string ExportGtcDetails =
    "Baut das GTC-Paket (.zip) einer Baugruppe und legt es im Zielverzeichnis ab.\n" +
    "\n" +
    "Verwendet exakt denselben Build-Kern wie der Viewer (GtcBuildService):\n" +
    "Patches, Stacker und StepOverrides sind identisch — die CLI ist die\n" +
    "skriptbare/automatisierbare Variante desselben Exports.\n" +
    "\n" +
    "Zero-config (wie der Viewer): es ist KEINE appsettings.json nötig. Alle Pfade\n" +
    "und der DB-Connection-String werden zur Laufzeit aufgelöst:\n" +
    "  * NET_PATH aus der Registry  HKLM\\SOFTWARE\\MDM\\NET_PATH\n" +
    "  * Connection-String aus       <NET_PATH>\\MdmConfig.xml\n" +
    "  * Tooling-Verzeichnisbaum     fest abgeleitet aus NET_PATH\n" +
    "    (Step / Parts / Assemblies / Picture / Drawing / property_mapping.json)\n" +
    "\n" +
    "Voraussetzungen:\n" +
    "  * MDM installiert (Registry-Eintrag NET_PATH gesetzt)\n" +
    "  * Die native Converter-DLL 'mdm_gtcparser.dll' muss NEBEN dieser EXE liegen\n" +
    "    (inkl. der zugehörigen plib_property_registry.json).\n" +
    "\n" +
    "Hinweis: Ohne --go2cam erzeugt die CLI ausschließlich das ZIP — die GO2cam-\n" +
    "Übergabe macht dann die aufrufende Software. Mit --go2cam stößt die CLI GO2cam\n" +
    "selbst an (siehe Option unten); dafür muss --output GO2cams Transfer-Verzeichnis sein.\n" +
    "\n" +
    "Exit-Codes:\n" +
    "  0  Erfolg — ZIP wurde geschrieben (Pfad steht in der Ausgabe)\n" +
    "  1  Setup-/Umgebungsfehler (NET_PATH fehlt, MdmConfig.xml unlesbar,\n" +
    "     Baugruppe nicht gefunden, property_mapping.json fehlt/ungültig)\n" +
    "  2  GTC-Build fehlgeschlagen — kein ZIP erzeugt\n" +
    "  3  ZIP erzeugt, aber --go2cam-Übergabe fehlgeschlagen (z.B. GO2cam läuft\n" +
    "     nicht). Das ZIP liegt im Zielverzeichnis; nur das GO2cam-Signal fehlte.\n" +
    "\n" +
    "Aufbau des Befehls:\n" +
    "  MdmTooling.Cli.exe  export-gtc  \"<Assembly-ID>\"  --output  \"<Zielpfad>\"\n" +
    "\n" +
    "    export-gtc        Der Befehl.\n" +
    "    \"<Assembly-ID>\"   Manufact_ID der Baugruppe, in Anfuehrungszeichen\n" +
    "                      (z.B. \"ASM 122630 8,6;1\").\n" +
    "    --output          Option fuer das Zielverzeichnis (optional, Kurzform -o).\n" +
    "    \"<Zielpfad>\"      Pfad, in den die .zip geschrieben wird (wird angelegt).\n" +
    "                      Ohne --output: aktuelles Verzeichnis.\n" +
    "    --go2cam          Optional. Stoesst nach dem Export GO2cam zur Konvertierung\n" +
    "                      an (wie 'Export GO2cam' im Viewer). Dann MUSS --output\n" +
    "                      GO2cams Transfer-Verzeichnis (ZZPDMGTC) sein.\n" +
    "\n" +
    "Beispiel (so laeuft es konkret):\n" +
    "  MdmTooling.Cli.exe export-gtc \"ASM 122630 8,6;1\" --output \"D:\\temp\\gtc\"\n" +
    "    -> liest die Baugruppe \"ASM 122630 8,6;1\" aus der MDM-DB\n" +
    "    -> baut das GTC-Paket (gleicher Kern wie der Viewer)\n" +
    "    -> schreibt  D:\\temp\\gtc\\<Baugruppe>.zip\n" +
    "\n" +
    "Mit GO2cam-Uebergabe (ZIP ins Transfer-Verzeichnis + Konvertierung anstossen):\n" +
    "  MdmTooling.Cli.exe export-gtc \"ASM 122630 8,6;1\" --output \"D:\\temp\\gtc\" --go2cam\n" +
    "    -> wie oben, danach: Handle aus HKCU\\Software\\MDM\\Go2CAMWnd lesen und\n" +
    "       GO2cam per Fenster-Message zur Konvertierung anstossen.\n" +
    "       Laeuft GO2cam nicht, bleibt das ZIP liegen (Hinweis, kein Abbruch).\n" +
    "\n" +
    "Ohne --output (ZIP landet im aktuellen Verzeichnis):\n" +
    "  MdmTooling.Cli.exe export-gtc \"ASM 615.301;1\"";

// Registry/Config-Auflösung erst im Handler, damit --help/--version auch ohne
// installiertes MDM (ohne NET_PATH) funktionieren.
exportGtc.SetHandler(async (InvocationContext ctx) =>
{
    ctx.ExitCode = await ExportGtcCommand.RunAsync(
        ctx.ParseResult.GetValueForArgument(idArg),
        ctx.ParseResult.GetValueForOption(outDirOpt)!,
        ctx.ParseResult.GetValueForOption(go2camOpt),
        ctx.ParseResult.GetValueForOption(mdmOpOpt));
});

// ---------------------------------------------------------------------------
// Root
// ---------------------------------------------------------------------------
var root = new RootCommand(
    "MDM Tooling CLI — exportiert MDM-Baugruppen als GTC-Paket (.zip) für GO2cam.\n" +
    "Zero-config: Pfade und DB-Connection kommen aus der Registry (NET_PATH) und\n" +
    "<NET_PATH>\\MdmConfig.xml — wie der Viewer. Gleicher Build-Kern, skriptbar.")
{
    exportGtc,
};

// Eigene Hilfe-Sektionen: Langtext + Voraussetzungen bei 'export-gtc -h',
// kurzer Verweis bei Root-'--help'.
var parser = new CommandLineBuilder(root)
    .UseDefaults()
    // Eigener Exception-Handler NACH UseDefaults (liegt dadurch außen und fängt
    // zuerst): protokolliert unbehandelte Ausnahmen mit VOLLEM Stacktrace ins Log,
    // statt wie der Default nur die Kurzmeldung. Exit-Code 70 (EX_SOFTWARE) grenzt
    // einen Absturz klar von den fachlichen Codes 1/2/3 ab.
    .UseExceptionHandler((ex, ctx) =>
    {
        RunLog.Exception(ex);
        ctx.ExitCode = 70;
    })
    .UseHelp(helpCtx =>
    {
        helpCtx.HelpBuilder.CustomizeLayout(_ =>
            HelpBuilder.Default.GetLayout().Append(ctx =>
            {
                // Sowohl Root-Help (--help/-h) als auch 'export-gtc -h' zeigen die
                // volle Hilfe — es gibt aktuell nur einen Befehl, deshalb soll jeder
                // Hilfe-Aufruf direkt alles erklären (Aufbau, Beispiele, Exit-Codes).
                ctx.Output.WriteLine();
                ctx.Output.WriteLine(ExportGtcDetails);
            }));
    })
    .Build();

var exitCode = await parser.InvokeAsync(args);

RunLog.Footer(exitCode);
if (RunLog.LogPath is not null)
    Console.Error.WriteLine($"[log] {RunLog.LogPath}");

// Nur beim ARGUMENTLOSEN Doppelklick (eigenes Fenster) auf Enter warten, damit die
// Hilfe lesbar bleibt. Bei einem echten Aufruf MIT Argumenten wird NIE gewartet —
// sonst würde die aufrufende Software, die auf das Prozessende wartet, blockieren.
// Für diesen Fall ist das Datei-Log der Weg, Fehler nachzulesen.
if (args.Length == 0 && LaunchedInOwnWindow())
{
    Console.Error.WriteLine();
    Console.Error.WriteLine($"[Exit-Code {exitCode}] — Enter drücken zum Schließen …");
    try { Console.ReadLine(); } catch { /* kein interaktives stdin, z.B. bei Redirect */ }
}

return exitCode;

// Prüft, ob dieser Prozess der einzige an der Konsole ist. Trifft zu, wenn die EXE
// per Doppelklick in einem frisch geöffneten Fenster läuft (nur dieser Prozess ist
// angehängt). Aus einer bestehenden Shell hängen mind. Shell + EXE an der Konsole.
static bool LaunchedInOwnWindow()
{
    try
    {
        var pids = new uint[8];
        return GetConsoleProcessList(pids, (uint)pids.Length) == 1;
    }
    catch { return false; } // im Zweifel nicht warten (kein Blockieren von Skripten)
}

[DllImport("kernel32.dll", SetLastError = true)]
static extern uint GetConsoleProcessList(uint[] lpdwProcessList, uint dwProcessCount);
