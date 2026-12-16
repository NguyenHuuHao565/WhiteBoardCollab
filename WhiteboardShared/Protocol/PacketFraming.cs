using System.Net.Sockets;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardShared.Protocol;

/// <summary>
/// Đóng khung và đọc gói tin length-prefix với phần đầu 8 byte cố định trên luồng TCP.
/// </summary>
public static class PacketFraming
{
    public static byte[] BuildPacket(
        MessageType type,
        PacketFlags flags,
        ushort clientId,
        ushort sequence,
        ReadOnlySpan<byte> payload)
    {
        if (payload.Length > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(payload), "Single packet payload exceeds 65535 bytes; use PacketFragmenter.");

        byte[] buffer = new byte[ProtocolConstants.HeaderSize + payload.Length];
        var header = new PacketHeader(type, flags, clientId, sequence, (ushort)payload.Length);
        header.WriteTo(buffer);
        if (!payload.IsEmpty)
            payload.CopyTo(buffer.AsSpan(ProtocolConstants.HeaderSize));
        return buffer;
    }

    public static async ValueTask<(PacketHeader Header, byte[] Payload)?> ReadPacketAsync(
        NetworkStream stream,
        CancellationToken ct)
    {
        byte[] headerBuf = new byte[ProtocolConstants.HeaderSize];
        int totalRead = 0;

        while (totalRead < ProtocolConstants.HeaderSize)
        {
            int read = await stream.ReadAsync(
                headerBuf.AsMemory(totalRead, ProtocolConstants.HeaderSize - totalRead),
                ct).ConfigureAwait(false);

            if (read == 0)
            {
                if (totalRead == 0)
                    return null; // Graceful close on packet boundary
                throw new EndOfStreamException("Connection closed mid-header.");
            }
            totalRead += read;
        }

        PacketHeader header = PacketHeader.ReadFrom(headerBuf);
        byte[] payload = header.PayloadLength == 0
            ? Array.Empty<byte>()
            : new byte[header.PayloadLength];

        if (header.PayloadLength > 0)
        {
            await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        }

        return (header, payload);
    }
}
