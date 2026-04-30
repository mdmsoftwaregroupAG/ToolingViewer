using MdmTooling.Core.Models;
using MdmTooling.Core.Util;

namespace MdmTooling.Core.Formats;

/// Reader for proprietary .AsmBuild assembly metadata files.
/// Format (reverse-engineered):
///   [0x00] int32  header marker (observed 0x68)
///   [0x04] str    full name      (UTF-16LE, 4-byte length-prefix in chars)
///   [...]  str    part number
///   [...]  str    reference / material id
///   [...]  str    code
///   [...]  str    description
///   [...]  floats header geometry block
///   [...]  records: { length-prefixed part-number string + ~196 bytes of floats }
public sealed class AsmBuildReader
{
    public AsmBuildDocument Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Parse(bytes, path);
    }

    public AsmBuildDocument Parse(byte[] bytes, string sourcePath = "")
    {
        var span = bytes.AsSpan();
        if (span.Length < 16)
            throw new InvalidDataException("File too small to be a valid .AsmBuild");

        int offset = 0;
        int headerMarker = BinaryReaderEx.ReadInt32(span, offset);
        offset += 4;

        if (headerMarker != 0x68)
        {
            // Not fatal — observed value across files but we accept and warn elsewhere.
        }

        var fullName    = BinaryReaderEx.ReadLengthPrefixedUtf16(span, ref offset);
        var partNumber  = BinaryReaderEx.ReadLengthPrefixedUtf16(span, ref offset);
        var reference   = BinaryReaderEx.ReadLengthPrefixedUtf16(span, ref offset);
        var code        = BinaryReaderEx.ReadLengthPrefixedUtf16(span, ref offset);
        var description = BinaryReaderEx.ReadLengthPrefixedUtf16(span, ref offset);

        // Header floats: continuous block until we hit the first sub-record.
        // A sub-record starts with a plausible length prefix (1..40) followed by UTF-16LE digits/dots.
        var headerFloats = ReadFloatsUntilNextStringRecord(span, offset, out int recordsStart);
        var children = ReadChildren(span, recordsStart);

        return new AsmBuildDocument
        {
            SourcePath   = sourcePath,
            FileSize     = bytes.Length,
            FullName     = fullName.TrimEnd('\0'),
            PartNumber   = partNumber.TrimEnd('\0'),
            Reference    = reference.TrimEnd('\0'),
            Code         = code.TrimEnd('\0'),
            Description  = description.TrimEnd('\0'),
            HeaderFloats = headerFloats,
            Children     = children,
        };
    }

    private static float[] ReadFloatsUntilNextStringRecord(ReadOnlySpan<byte> data, int start, out int recordStart)
    {
        // Walk forward in 4-byte steps; when we find a length prefix that points to
        // a plausible UTF-16LE part-number string, stop. Floats until then.
        int p = start;
        var floats = new List<float>();
        while (p + 8 <= data.Length)
        {
            if (LooksLikeStringRecord(data, p))
                break;
            floats.Add(BinaryReaderEx.ReadFloat(data, p));
            p += 4;
        }
        recordStart = p;
        return floats.ToArray();
    }

    private static bool LooksLikeStringRecord(ReadOnlySpan<byte> data, int offset)
    {
        if (offset + 8 > data.Length) return false;
        int len = BinaryReaderEx.ReadInt32(data, offset);
        // Real part-numbers observed: 7..40 chars, always include a digit and usually a dot.
        // Reject very short strings (1..4) and tiny counters (which produce "0".."ZZZ").
        if (len < 5 || len > 40) return false;
        int byteCount = len * 2;
        if (offset + 4 + byteCount > data.Length) return false;
        bool hasDigit = false;
        for (int i = 0; i < len; i++)
        {
            byte lo = data[offset + 4 + i * 2];
            byte hi = data[offset + 4 + i * 2 + 1];
            if (hi != 0) return false;
            bool isPart = (lo >= '0' && lo <= '9') || lo == '.' || lo == '-' || lo == '_'
                        || (lo >= 'A' && lo <= 'Z') || (lo >= 'a' && lo <= 'z') || lo == ' ';
            if (!isPart) return false;
            if (lo >= '0' && lo <= '9') hasDigit = true;
        }
        return hasDigit;
    }

    private static List<AsmBuildChild> ReadChildren(ReadOnlySpan<byte> data, int start)
    {
        var children = new List<AsmBuildChild>();
        int p = start;
        while (p + 8 <= data.Length)
        {
            if (!LooksLikeStringRecord(data, p))
            {
                p += 4;
                continue;
            }

            int childStart = p;
            string id;
            try { id = BinaryReaderEx.ReadLengthPrefixedUtf16(data, ref p); }
            catch { break; }

            // Collect floats until next string record OR end of file.
            int floatsStart = p;
            while (p + 4 <= data.Length && !LooksLikeStringRecord(data, p))
                p += 4;

            int floatCount = (p - floatsStart) / 4;
            var floats = BinaryReaderEx.ReadFloats(data, floatsStart, floatCount);

            children.Add(new AsmBuildChild
            {
                PartNumber = id.TrimEnd('\0'),
                Offset     = childStart,
                Floats     = floats,
            });
        }
        return children;
    }
}
