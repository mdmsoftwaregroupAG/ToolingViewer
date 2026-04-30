using System.Buffers.Binary;
using System.Text;

namespace MdmTooling.Core.Util;

internal static class BinaryReaderEx
{
    public static int ReadInt32(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));

    public static float ReadFloat(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadSingleLittleEndian(data.Slice(offset, 4));

    /// Reads UTF-16LE string with 4-byte little-endian length prefix (in characters).
    /// Returns the string and advances `offset` past the string bytes.
    public static string ReadLengthPrefixedUtf16(ReadOnlySpan<byte> data, ref int offset)
    {
        int charCount = ReadInt32(data, offset);
        offset += 4;
        if (charCount <= 0 || charCount > 1024)
            throw new InvalidDataException($"Invalid string length {charCount} at offset {offset - 4}");
        int byteCount = charCount * 2;
        if (offset + byteCount > data.Length)
            throw new InvalidDataException($"String of {charCount} chars exceeds buffer at offset {offset}");
        var s = Encoding.Unicode.GetString(data.Slice(offset, byteCount));
        offset += byteCount;
        return s;
    }

    public static float[] ReadFloats(ReadOnlySpan<byte> data, int offset, int count)
    {
        var result = new float[count];
        for (int i = 0; i < count; i++)
            result[i] = ReadFloat(data, offset + i * 4);
        return result;
    }
}
