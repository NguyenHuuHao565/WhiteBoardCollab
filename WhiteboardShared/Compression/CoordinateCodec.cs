using System.Buffers;
using System.Buffers.Binary;
using WhiteboardShared.Constants;
using WhiteboardShared.Models;

namespace WhiteboardShared.Compression;

/// <summary>
/// Mã hóa và giải mã tọa độ nét vẽ bằng Delta + ZigZag + Varint (LEB128),
/// kèm các hàm lọc điểm gần và giản lược Ramer–Douglas–Peucker.
/// </summary>
public static class CoordinateCodec
{
    public static uint ZigZagEncode(int n) => (uint)((n << 1) ^ (n >> 31));

    public static int ZigZagDecode(uint z) => (int)(z >> 1) ^ -(int)(z & 1);

    public static int WriteVarUInt(Span<byte> dst, uint v)
    {
        int i = 0;
        while (v >= 0x80)
        {
            dst[i++] = (byte)(v | 0x80);
            v >>= 7;
        }
        dst[i++] = (byte)v;
        return i;
    }

    public static uint ReadVarUInt(ReadOnlySpan<byte> src, ref int offset)
    {
        uint result = 0;
        int shift = 0;
        while (true)
        {
            if (offset >= src.Length)
                throw new InvalidDataException("Unexpected end of buffer while reading varint.");

            byte b = src[offset++];
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return result;

            shift += 7;
            if (shift >= 35)
                throw new InvalidDataException("Varint exceeds 32-bit unsigned integer range.");
        }
    }

    public static byte[] EncodePoints(IReadOnlyList<StrokePoint> points)
    {
        // Worst case: 5 bytes count + 4 bytes first point + 10 bytes per remaining point
        int maxBytes = 5 + (points.Count == 0 ? 0 : 4 + (points.Count - 1) * 10);
        byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int written = EncodePointsToSpan(points, rented);
            return rented.AsSpan(0, written).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public static int EncodePointsToSpan(IReadOnlyList<StrokePoint> points, Span<byte> dst)
    {
        int offset = WriteVarUInt(dst, (uint)points.Count);
        if (points.Count == 0)
            return offset;

        StrokePoint prev = points[0];
        BinaryPrimitives.WriteInt16LittleEndian(dst.Slice(offset, 2), prev.X);
        offset += 2;
        BinaryPrimitives.WriteInt16LittleEndian(dst.Slice(offset, 2), prev.Y);
        offset += 2;

        for (int i = 1; i < points.Count; i++)
        {
            StrokePoint cur = points[i];
            int dx = cur.X - prev.X;
            int dy = cur.Y - prev.Y;
            offset += WriteVarUInt(dst[offset..], ZigZagEncode(dx));
            offset += WriteVarUInt(dst[offset..], ZigZagEncode(dy));
            prev = cur;
        }

        return offset;
    }

    public static List<StrokePoint> DecodePoints(ReadOnlySpan<byte> data, ref int offset)
    {
        uint count = ReadVarUInt(data, ref offset);
        if (count > 1_000_000)
            throw new InvalidDataException($"Point count {count} is out of bounds.");

        var points = new List<StrokePoint>((int)count);
        if (count == 0)
            return points;

        if (offset + 4 > data.Length)
            throw new InvalidDataException("Buffer too short for initial StrokePoint.");

        short x = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset, 2));
        offset += 2;
        short y = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset, 2));
        offset += 2;
        points.Add(new StrokePoint(x, y));

        for (uint i = 1; i < count; i++)
        {
            int dx = ZigZagDecode(ReadVarUInt(data, ref offset));
            int dy = ZigZagDecode(ReadVarUInt(data, ref offset));
            x = (short)(x + dx);
            y = (short)(y + dy);
            points.Add(new StrokePoint(x, y));
        }

        return points;
    }

    public static void WritePoints(BinaryWriter writer, IReadOnlyList<StrokePoint> points)
    {
        byte[] encoded = EncodePoints(points);
        writer.Write(encoded);
    }

    public static List<StrokePoint> ReadPoints(BinaryReader reader)
    {
        uint count = ReadVarUInt(reader);
        if (count > 1_000_000)
            throw new InvalidDataException($"Point count {count} is out of bounds.");

        var points = new List<StrokePoint>((int)count);
        if (count == 0)
            return points;

        short x = reader.ReadInt16();
        short y = reader.ReadInt16();
        points.Add(new StrokePoint(x, y));

        for (uint i = 1; i < count; i++)
        {
            int dx = ZigZagDecode(ReadVarUInt(reader));
            int dy = ZigZagDecode(ReadVarUInt(reader));
            x = (short)(x + dx);
            y = (short)(y + dy);
            points.Add(new StrokePoint(x, y));
        }

        return points;
    }

    private static uint ReadVarUInt(BinaryReader reader)
    {
        uint result = 0;
        int shift = 0;
        while (true)
        {
            byte b = reader.ReadByte();
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return result;

            shift += 7;
            if (shift >= 35)
                throw new InvalidDataException("Varint exceeds 32-bit unsigned integer range.");
        }
    }

    /// <summary>
    /// Lọc bỏ các điểm liên tiếp có bình phương khoảng cách nhỏ hơn minDistSq (mặc định 2px).
    /// </summary>
    public static List<StrokePoint> FilterClosePoints(
        IReadOnlyList<StrokePoint> points,
        int minDistSq = ProtocolConstants.MinPointDistanceSq)
    {
        if (points.Count <= 2)
            return new List<StrokePoint>(points);

        var result = new List<StrokePoint>(points.Count) { points[0] };
        StrokePoint lastKept = points[0];

        for (int i = 1; i < points.Count - 1; i++)
        {
            int dx = points[i].X - lastKept.X;
            int dy = points[i].Y - lastKept.Y;
            if (dx * dx + dy * dy >= minDistSq)
            {
                result.Add(points[i]);
                lastKept = points[i];
            }
        }

        result.Add(points[^1]);
        return result;
    }

    /// <summary>
    /// Giản lược nét vẽ đã hoàn tất bằng thuật toán Ramer–Douglas–Peucker.
    /// </summary>
    public static List<StrokePoint> SimplifyRdp(IReadOnlyList<StrokePoint> points, double epsilon = 1.2)
    {
        if (points.Count <= 2)
            return new List<StrokePoint>(points);

        bool[] keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;

        var stack = new Stack<(int Start, int End)>();
        stack.Push((0, points.Count - 1));

        double epsSq = epsilon * epsilon;

        while (stack.Count > 0)
        {
            var (start, end) = stack.Pop();
            if (end - start <= 1)
                continue;

            double maxDistSq = -1;
            int maxIndex = -1;

            StrokePoint a = points[start];
            StrokePoint b = points[end];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;

            for (int i = start + 1; i < end; i++)
            {
                double distSq = PerpendicularDistanceSq(points[i], a, b, dx, dy, lenSq);
                if (distSq > maxDistSq)
                {
                    maxDistSq = distSq;
                    maxIndex = i;
                }
            }

            if (maxDistSq > epsSq && maxIndex != -1)
            {
                keep[maxIndex] = true;
                stack.Push((start, maxIndex));
                stack.Push((maxIndex, end));
            }
        }

        var simplified = new List<StrokePoint>();
        for (int i = 0; i < points.Count; i++)
        {
            if (keep[i])
                simplified.Add(points[i]);
        }
        return simplified;
    }

    private static double PerpendicularDistanceSq(
        StrokePoint p,
        StrokePoint a,
        StrokePoint b,
        double dx,
        double dy,
        double lenSq)
    {
        if (lenSq == 0)
        {
            double px = p.X - a.X;
            double py = p.Y - a.Y;
            return px * px + py * py;
        }

        double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
        t = Math.Clamp(t, 0.0, 1.0);
        double projX = a.X + t * dx;
        double projY = a.Y + t * dy;
        double rx = p.X - projX;
        double ry = p.Y - projY;
        return rx * rx + ry * ry;
    }
}
