using WhiteboardShared.Compression;
using WhiteboardShared.Models;

namespace WhiteboardShared.Tests;

public class CoordinateCodecTests
{
    [Theory]
    [InlineData(0, 0u)]
    [InlineData(-1, 1u)]
    [InlineData(1, 2u)]
    [InlineData(-2, 3u)]
    [InlineData(2, 4u)]
    [InlineData(63, 126u)]
    [InlineData(-64, 127u)]
    [InlineData(64, 128u)]
    [InlineData(-300, 599u)]
    public void ZigZag_MatchesTable29(int input, uint expected)
    {
        uint encoded = CoordinateCodec.ZigZagEncode(input);
        Assert.Equal(expected, encoded);
        Assert.Equal(input, CoordinateCodec.ZigZagDecode(encoded));
    }

    [Fact]
    public void VarInt_300_MatchesTable210()
    {
        Span<byte> buf = stackalloc byte[5];
        int len = CoordinateCodec.WriteVarUInt(buf, 300);
        Assert.Equal(2, len);
        Assert.Equal(0xAC, buf[0]);
        Assert.Equal(0x02, buf[1]);

        int offset = 0;
        uint decoded = CoordinateCodec.ReadVarUInt(buf[..len], ref offset);
        Assert.Equal(300u, decoded);
        Assert.Equal(2, offset);
    }

    [Theory]
    [InlineData(0u, 1)]
    [InlineData(127u, 1)]
    [InlineData(128u, 2)]
    [InlineData(16383u, 2)]
    [InlineData(16384u, 3)]
    [InlineData(uint.MaxValue, 5)]
    public void VarInt_BoundaryValues_RoundTrip(uint value, int expectedBytes)
    {
        Span<byte> buf = stackalloc byte[5];
        int len = CoordinateCodec.WriteVarUInt(buf, value);
        Assert.Equal(expectedBytes, len);

        int offset = 0;
        uint decoded = CoordinateCodec.ReadVarUInt(buf[..len], ref offset);
        Assert.Equal(value, decoded);
        Assert.Equal(len, offset);
    }

    [Fact]
    public void EncodePoints_MatchesFigure29_ExactBytes()
    {
        var points = new List<StrokePoint>
        {
            new(100, 200),
            new(103, 201),
            new(105, 199),
            new(104, 195)
        };

        byte[] encoded = CoordinateCodec.EncodePoints(points);

        // 1 byte count (0x04) + 10 bytes tọa độ theo Hình 2.9
        byte[] expected = { 0x04, 0x64, 0x00, 0xC8, 0x00, 0x06, 0x02, 0x04, 0x03, 0x01, 0x07 };
        Assert.Equal(expected, encoded);

        int offset = 0;
        var decoded = CoordinateCodec.DecodePoints(encoded, ref offset);
        Assert.Equal(points, decoded);
        Assert.Equal(encoded.Length, offset);
    }

    [Fact]
    public void EncodeDecode_500Points_RoundTrip()
    {
        var rng = new Random(42);
        var points = new List<StrokePoint>(500);
        short x = 500, y = 400;
        for (int i = 0; i < 500; i++)
        {
            x = (short)Math.Clamp(x + rng.Next(-15, 16), 0, 1920);
            y = (short)Math.Clamp(y + rng.Next(-15, 16), 0, 1080);
            points.Add(new StrokePoint(x, y));
        }

        byte[] encoded = CoordinateCodec.EncodePoints(points);
        int offset = 0;
        var decoded = CoordinateCodec.DecodePoints(encoded, ref offset);
        Assert.Equal(points, decoded);
    }

    [Fact]
    public void FilterClosePoints_RemovesTooCloseIntermediatePoints()
    {
        var pts = new List<StrokePoint>
        {
            new(10, 10),
            new(11, 10), // dist^2 = 1 < 4 -> bỏ
            new(11, 11), // dist^2 = 2 < 4 -> bỏ
            new(15, 10), // dist^2 = 25 >= 4 -> giữ
            new(16, 10)  // điểm cuối luôn giữ
        };

        var filtered = CoordinateCodec.FilterClosePoints(pts, minDistSq: 4);
        Assert.Equal(new[] { new StrokePoint(10, 10), new StrokePoint(15, 10), new StrokePoint(16, 10) }, filtered);
    }

    [Fact]
    public void SimplifyRdp_RemovesCollinearPoints()
    {
        var pts = new List<StrokePoint>
        {
            new(0, 0),
            new(50, 0),
            new(100, 0),
            new(150, 80),
            new(200, 80),
            new(300, 80)
        };

        var simplified = CoordinateCodec.SimplifyRdp(pts, epsilon: 1.0);
        Assert.True(simplified.Count < pts.Count);
        Assert.Equal(pts[0], simplified[0]);
        Assert.Equal(pts[^1], simplified[^1]);
    }
}
