using System.Runtime.InteropServices;

namespace MdmTooling.Gtc.Native;

public sealed record GtcIssue(GtcParserNative.Severity Severity, string? Code, string? Message, string? JsonPath);

public sealed record GtcConvertResult(
    bool Success,
    int ProductsWritten,
    int ProductsTotal,
    string? ZipPath,
    string? OutputDir,
    string? Error,
    IReadOnlyList<GtcIssue> Issues);

public sealed class GtcConverter : IDisposable
{
    private IntPtr _handle;
    private readonly string _dllDir;

    public GtcConverter(string dllDirectory, bool strictValidation = true, bool generateZip = true, bool collectAssets = true, string? assetSearchPath = null)
    {
        _dllDir = dllDirectory;
        // Ensure DLL is locatable: tell the loader about the directory.
        if (Directory.Exists(dllDirectory))
            SetDllDirectory(dllDirectory);

        GtcParserNative.mdm_gtc_config_init_default(out var cfg);
        cfg.strict_validation = strictValidation ? 1 : 0;
        cfg.generate_zip      = generateZip ? 1 : 0;
        cfg.collect_assets    = collectAssets ? 1 : 0;
        cfg.enable_auto_fix   = 1;
        cfg.generate_p21      = 1;

        var assetPathPtr = GtcParserNative.ToUtf8(assetSearchPath);
        cfg.asset_search_path_utf8 = assetPathPtr;

        try
        {
            var rc = GtcParserNative.mdm_gtc_converter_create(ref cfg, out _handle);
            if (rc != GtcParserNative.Status.OK || _handle == IntPtr.Zero)
            {
                var err = GtcParserNative.FromUtf8(GtcParserNative.mdm_gtc_last_error_utf8());
                throw new InvalidOperationException($"mdm_gtc_converter_create failed (rc={rc}): {err}");
            }
        }
        finally
        {
            if (assetPathPtr != IntPtr.Zero) Marshal.FreeHGlobal(assetPathPtr);
        }
    }

    public string LibraryVersion()
        => GtcParserNative.FromUtf8(GtcParserNative.mdm_gtc_version()) ?? "?";

    public uint AbiVersion()
        => GtcParserNative.mdm_gtc_abi_version();

    public GtcConvertResult Convert(string catalogJsonPath, string outputDirectory)
    {
        IntPtr inPtr = GtcParserNative.ToUtf8(catalogJsonPath);
        IntPtr outPtr = GtcParserNative.ToUtf8(outputDirectory);
        IntPtr res = IntPtr.Zero;
        try
        {
            Directory.CreateDirectory(outputDirectory);
            var rc = GtcParserNative.mdm_gtc_convert(_handle, inPtr, outPtr, out res);

            var issues = ReadIssues(res);
            string? zip = GtcParserNative.FromUtf8(GtcParserNative.mdm_gtc_result_zip_path_utf8(res));
            string? dir = GtcParserNative.FromUtf8(GtcParserNative.mdm_gtc_result_output_dir_utf8(res));
            int wrote = GtcParserNative.mdm_gtc_result_products_written(res);
            int total = GtcParserNative.mdm_gtc_result_products_total(res);
            string? err = rc == GtcParserNative.Status.OK ? null
                : GtcParserNative.FromUtf8(GtcParserNative.mdm_gtc_last_error_utf8());

            return new GtcConvertResult(rc == GtcParserNative.Status.OK, wrote, total, zip, dir, err, issues);
        }
        finally
        {
            if (res != IntPtr.Zero) GtcParserNative.mdm_gtc_result_destroy(res);
            if (inPtr != IntPtr.Zero) Marshal.FreeHGlobal(inPtr);
            if (outPtr != IntPtr.Zero) Marshal.FreeHGlobal(outPtr);
        }
    }

    private static List<GtcIssue> ReadIssues(IntPtr res)
    {
        var list = new List<GtcIssue>();
        if (res == IntPtr.Zero) return list;
        int n = GtcParserNative.mdm_gtc_result_issue_count(res);
        for (int i = 0; i < n; i++)
        {
            var rc = GtcParserNative.mdm_gtc_result_issue_get(res, i,
                out var sev, out var code, out var msg, out var path);
            if (rc != GtcParserNative.Status.OK) continue;
            list.Add(new GtcIssue(sev,
                GtcParserNative.FromUtf8(code),
                GtcParserNative.FromUtf8(msg),
                GtcParserNative.FromUtf8(path)));
        }
        return list;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            GtcParserNative.mdm_gtc_converter_destroy(_handle);
            _handle = IntPtr.Zero;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);
}
