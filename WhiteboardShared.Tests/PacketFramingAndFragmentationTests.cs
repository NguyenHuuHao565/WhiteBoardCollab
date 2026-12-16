using System.Net;
using System.Net.Sockets;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;
using WhiteboardShared.Protocol;

namespace WhiteboardShared.Tests;

public class PacketFramingAndFragmentationTests
{
    [Fact]
    public void PacketHeader_WriteAndRead_RoundTrip()
    {
        var original = new PacketHeader(
            MessageType.PointsLive,
            PacketFlags.Compressed | PacketFlags.EndOfStroke,
            ClientId: 42,
            Sequence: 65530,
            PayloadLength: 1024);

        byte[] buf = new byte[ProtocolConstants.HeaderSize];
        original.WriteTo(buf);

        PacketHeader decoded = PacketHeader.ReadFrom(buf);
        Assert.Equal(original, decoded);
    }

    [Fact]
    public async Task PacketFraming_ReadsExactMessageAcrossSplitTcpWrites()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        byte[] payload = new byte[300];
        Random.Shared.NextBytes(payload);
        byte[] packet = PacketFraming.BuildPacket(MessageType.StrokeCommit, PacketFlags.None, 7, 15, payload);

        var serverTask = Task.Run(async () =>
        {
            using TcpClient serverClient = await listener.AcceptTcpClientAsync();
            using NetworkStream ns = serverClient.GetStream();
            return await PacketFraming.ReadPacketAsync(ns, CancellationToken.None);
        });

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        using NetworkStream clientStream = client.GetStream();

        // Gửi từng mảnh nhỏ (3 byte, 5 byte, 17 byte...) để kiểm chứng framing trên luồng byte TCP
        int offset = 0;
        while (offset < packet.Length)
        {
            int step = Math.Min(7, packet.Length - offset);
            await clientStream.WriteAsync(packet.AsMemory(offset, step));
            await clientStream.FlushAsync();
            offset += step;
        }

        var received = await serverTask;
        Assert.NotNull(received);
        Assert.Equal(MessageType.StrokeCommit, received.Value.Header.Type);
        Assert.Equal((ushort)7, received.Value.Header.ClientId);
        Assert.Equal((ushort)300, received.Value.Header.PayloadLength);
        Assert.Equal(payload, received.Value.Payload);
    }

    [Fact]
    public void PacketFragmenter_SmallPayload_ReturnsSingleUnfragmentedPacket()
    {
        byte[] payload = { 1, 2, 3, 4, 5 };
        var packets = PacketFragmenter.Fragment(MessageType.JoinRoom, PacketFlags.None, 1, 0, payload);

        Assert.Single(packets);
        var header = PacketHeader.ReadFrom(packets[0]);
        Assert.False(header.Flags.HasFlag(PacketFlags.Fragmented));
        Assert.Equal(5, header.PayloadLength);
    }

    [Fact]
    public void PacketFragmenterAndReassembler_LargePayloadOver65KB_RoundTrip()
    {
        byte[] largePayload = new byte[110_000];
        Random.Shared.NextBytes(largePayload);

        var packets = PacketFragmenter.Fragment(
            MessageType.RoomState,
            PacketFlags.Compressed,
            0,
            0,
            largePayload);

        Assert.True(packets.Count >= 4);

        var reassembler = new PacketReassembler();
        PacketHeader assembledHeader = default;
        byte[]? assembledPayload = null;

        for (int i = 0; i < packets.Count; i++)
        {
            var h = PacketHeader.ReadFrom(packets[i]);
            byte[] chunk = packets[i].AsSpan(ProtocolConstants.HeaderSize).ToArray();
            bool complete = reassembler.TryProcess(h, chunk, out assembledHeader, out var full);
            Assert.Equal(i == packets.Count - 1, complete);
            if (complete)
                assembledPayload = full;
        }

        Assert.NotNull(assembledPayload);
        Assert.Equal(largePayload, assembledPayload);
        Assert.True(assembledHeader.Flags.HasFlag(PacketFlags.Compressed));
        Assert.False(assembledHeader.Flags.HasFlag(PacketFlags.Fragmented));
    }

    [Fact]
    public void SequenceHelper_IsNewer_Handles16BitWrapAround()
    {
        Assert.True(SequenceHelper.IsNewer(2, 1));
        Assert.False(SequenceHelper.IsNewer(1, 2));
        Assert.False(SequenceHelper.IsNewer(5, 5));

        // Quay vòng 65535 -> 0, 1 (RFC 1982)
        Assert.True(SequenceHelper.IsNewer(0, 65535));
        Assert.True(SequenceHelper.IsNewer(1, 65535));
        Assert.False(SequenceHelper.IsNewer(65535, 1));
    }
}
