using System.IO.Compression;

namespace WhiteboardShared.Compression;

/// <summary>
/// Hỗ trợ nén và giải nén dữ liệu bằng thuật toán Deflate (System.IO.Compression).
/// </summary>
public static class DeflateHelper
{
    public static byte[] Compress(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data);
        }
        return output.ToArray();
    }

    public static byte[] Decompress(ReadOnlySpan<byte> compressedData)
    {
        using var input = new MemoryStream(compressedData.ToArray());
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);
        return output.ToArray();
    }
}
