using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using MdmTooling.Cli.Commands;

// Konsole auf UTF-8, damit Umlaute/Sonderzeichen in der Hilfe nicht zerschossen
// werden (Default-Codepage von cmd.exe mappt z.B. '—' falsch). Best-effort.
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* z.B. bei Redirect */ }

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
    idArg, outDirOpt, go2camOpt,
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
        ctx.ParseResult.GetValueForOption(go2camOpt));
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

return await parser.InvokeAsync(args);
