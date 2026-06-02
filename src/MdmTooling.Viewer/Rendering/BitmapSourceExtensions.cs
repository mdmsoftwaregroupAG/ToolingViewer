using System.IO;
using System.Windows.Media.Imaging;

namespace MdmTooling.Viewer.Rendering;

public static class BitmapSourceExtensions
{
    /// Schreibt eine BitmapSource als PNG. Best-effort: bei IO-Fehler
    /// (z.B. Lock auf Cloud-Sync-Folder) gibt false zurueck statt zu
    /// werfen — der Konsument entscheidet ob das fatal ist.
    public static bool SaveAsPng(this BitmapSource bmp, string filePath)
    {
        try
        {
            using var fs = File.Create(filePath);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            enc.Save(fs);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
