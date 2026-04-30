using System.CommandLine;
using Microsoft.Extensions.Configuration;
using MdmTooling.Cli;
using MdmTooling.Cli.Commands;

// Search appsettings.json in this order:
//   1. MDMTOOLING_CONFIG env var (absolute path)
//   2. <exe-dir>\config\appsettings.json
//   3. dev fallback: ..\..\..\..\..\config\appsettings.json
string? configPath =
    Environment.GetEnvironmentVariable("MDMTOOLING_CONFIG") is { Length: > 0 } envPath && File.Exists(envPath) ? envPath
    : File.Exists(Path.Combine(AppContext.BaseDirectory, "config", "appsettings.json"))
        ? Path.Combine(AppContext.BaseDirectory, "config", "appsettings.json")
    : File.Exists(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "config", "appsettings.json")))
        ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "config", "appsettings.json"))
    : null;

var builder = new ConfigurationBuilder();
if (configPath != null) builder.AddJsonFile(configPath, optional: false);
var config = builder.Build();
if (configPath != null) Console.Error.WriteLine($"[mdm] config: {configPath}");

var opts = new AppOptions
{
    ConnectionString = config.GetConnectionString("Mdm") ?? "",
    Paths = config.GetSection("Paths").Get<PathsOptions>() ?? new(),
};
opts.Paths.ApplyDefaults();

// ---- Commands ---------------------------------------------------------------
var fileArg     = new Argument<string>("file", "Path to .AsmBuild or .MdmPrt file");
var idArg       = new Argument<string>("manufact-id", "Manufact_ID, e.g. 'ASM 615.301;1'");
var outDirOpt   = new Option<string>("--output", () => @"C:\Temp\file\out", "Output directory");
var topOpt      = new Option<int?>("--top", () => 30, "Limit number of rows");
var meshOpt     = new Option<bool>("--mesh", () => false, "Decode raw mesh floats");

var readAsm = new Command("read-asm", "Read .AsmBuild metadata file") { fileArg };
readAsm.SetHandler((string f) => ReadAsmCommand.Run(f), fileArg);

var readPrt = new Command("read-prt", "Read .MdmPrt geometry file (header)") { fileArg, meshOpt };
readPrt.SetHandler((string f, bool m) => ReadPrtCommand.Run(f, m), fileArg, meshOpt);

var dbList = new Command("db-list", "List ToolAssembly entries from DB") { topOpt };
dbList.SetHandler((int? top) => DbCommands.ListAsync(opts.ConnectionString, top), topOpt);

var dbShow = new Command("db-show", "Show one ToolAssembly with children") { idArg };
dbShow.SetHandler((string id) => DbCommands.ShowAsync(opts.ConnectionString, id), idArg);

var exportGtc = new Command("export-gtc", "Export GTC package for an assembly") { idArg, outDirOpt };
exportGtc.SetHandler((string id, string outDir) => ExportGtcCommand.RunAsync(opts, id, outDir), idArg, outDirOpt);

var mergeRest = new Argument<string[]>("args") { Arity = ArgumentArity.OneOrMore };
var mergeStep = new Command("merge-step", "Merge insert STEP files into a host STEP at given placements") { mergeRest };
mergeStep.SetHandler((string[] a) => MergeStepCommand.Run(a), mergeRest);

var root = new RootCommand("MDM Tooling CLI — read/export AsmBuild + MdmPrt + GTC")
{
    readAsm, readPrt, dbList, dbShow, exportGtc, mergeStep,
};

return await root.InvokeAsync(args);
