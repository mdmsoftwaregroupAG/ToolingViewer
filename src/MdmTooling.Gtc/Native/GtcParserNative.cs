using System.Runtime.InteropServices;
using System.Text;

namespace MdmTooling.Gtc.Native;

/// P/Invoke wrapper for mdm_gtcparser.dll.
/// API mirrors the C-ABI documented in gtcparser.h.
public static class GtcParserNative
{
    public const string DllName = "mdm_gtcparser.dll";

    [StructLayout(LayoutKind.Sequential)]
    public struct Config
    {
        public uint   size;
        public IntPtr registry_path_utf8;
        public IntPtr asset_search_path_utf8;
        public int    strict_validation;
        public int    generate_p21;
        public int    generate_zip;
        public int    keep_unpacked;
        public int    collect_assets;
        public int    enable_auto_fix;
    }

    public enum Status { OK = 0, InvalidArg = 1, Io = 2, Parse = 3, Validate = 4, Write = 5, Zip = 6, Internal = 99 }
    public enum Severity { Info = 0, Warn = 1, Error = 2, Fatal = 3 }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mdm_gtc_version();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint   mdm_gtc_abi_version();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void   mdm_gtc_config_init_default(out Config cfg);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern Status mdm_gtc_converter_create(ref Config cfg, out IntPtr h);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void   mdm_gtc_converter_destroy(IntPtr h);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern Status mdm_gtc_validate(IntPtr h, IntPtr json_utf8, out IntPtr result);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern Status mdm_gtc_convert(IntPtr h, IntPtr json_utf8, IntPtr out_utf8, out IntPtr result);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int    mdm_gtc_result_issue_count(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern Status mdm_gtc_result_issue_get(IntPtr r, int i, out Severity sev, out IntPtr code, out IntPtr msg, out IntPtr path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mdm_gtc_result_zip_path_utf8(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mdm_gtc_result_output_dir_utf8(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int    mdm_gtc_result_products_written(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int    mdm_gtc_result_products_total(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void   mdm_gtc_result_destroy(IntPtr r);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mdm_gtc_last_error_utf8();

    public static IntPtr ToUtf8(string? s)
    {
        if (string.IsNullOrEmpty(s)) return IntPtr.Zero;
        var bytes = Encoding.UTF8.GetBytes(s + '\0');
        var p = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, p, bytes.Length);
        return p;
    }

    public static string? FromUtf8(IntPtr p)
    {
        if (p == IntPtr.Zero) return null;
        int len = 0;
        while (Marshal.ReadByte(p, len) != 0) len++;
        var buf = new byte[len];
        Marshal.Copy(p, buf, 0, len);
        return Encoding.UTF8.GetString(buf);
    }
}
