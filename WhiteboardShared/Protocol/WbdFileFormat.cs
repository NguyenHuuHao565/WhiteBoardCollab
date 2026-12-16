using System.Text;
using WhiteboardShared.Compression;
using WhiteboardShared.Models;

namespace WhiteboardShared.Protocol;

/// <summary>
/// Định dạng tệp bảng vẽ .wbd: Magic "WBD1" (4B) + Version (1B) + Deflate(nhị phân danh sách Stroke).
/// </summary>
public static class WbdFileFormat
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("WBD1");
    private const byte CurrentVersion = 1;

    public static byte[] Encode(IReadOnlyList<Stroke> strokes)
    {
        using var bodyStream = new MemoryStream();
        using (var bw = new BinaryWriter(bodyStream, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write(strokes.Count);
            foreach (var stroke in strokes)
                PacketSerializer.WriteStrokeBody(bw, stroke);
        }

        byte[] compressed = DeflateHelper.Compress(bodyStream.ToArray());
        byte[] fileBytes = new byte[Magic.Length + 1 + compressed.Length];
        Magic.CopyTo(fileBytes, 0);
        fileBytes[4] = CurrentVersion;
        compressed.CopyTo(fileBytes, 5);
        return fileBytes;
    }

    public static List<Stroke> Decode(ReadOnlySpan<byte> fileBytes)
    {
        if (fileBytes.Length < 5 || !fileBytes[..4].SequenceEqual(Magic))
            throw new InvalidDataException("Tệp không đúng định dạng bảng trắng .wbd.");

        byte version = fileBytes[4];
        if (version != CurrentVersion)
            throw new InvalidDataException($"Phiên bản tệp .wbd ({version}) không được hỗ trợ.");

        byte[] raw = DeflateHelper.Decompress(fileBytes[5..]);
        using var ms = new MemoryStream(raw);
        using var br = new BinaryReader(ms, Encoding.UTF8);

        int count = br.ReadInt32();
        var strokes = new List<Stroke>(count);
        for (int i = 0; i < count; i++)
            strokes.Add(PacketSerializer.ReadStrokeBody(br));
        return strokes;
    }

    public static void SaveToFile(string filePath, IReadOnlyList<Stroke> strokes)
        => File.WriteAllBytes(filePath, Encode(strokes));

    public static List<Stroke> LoadFromFile(string filePath)
        => Decode(File.ReadAllBytes(filePath));
}
