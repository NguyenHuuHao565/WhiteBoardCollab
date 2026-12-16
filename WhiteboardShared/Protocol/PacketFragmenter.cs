using WhiteboardShared.Constants;
using WhiteboardShared.Enums;
using WhiteboardShared.Models;

namespace WhiteboardShared.Protocol;

/// <summary>
/// Chia mảnh các gói tin TCP có kích thước lớn (ví dụ ROOM_STATE, LOAD_BOARD, STROKE_COMMIT dài)
/// vượt ngưỡng chunk hoặc giới hạn 65.535 byte của PayloadLength 2 byte.
/// </summary>
public static class PacketFragmenter
{
    public static List<byte[]> Fragment(
        MessageType type,
        PacketFlags baseFlags,
        ushort clientId,
        ushort sequence,
        ReadOnlySpan<byte> payload,
        int maxChunkSize = ProtocolConstants.MaxTcpChunkPayload)
    {
        if (payload.Length <= maxChunkSize)
        {
            return new List<byte[]>(1)
            {
                PacketFraming.BuildPacket(type, baseFlags, clientId, sequence, payload)
            };
        }

        int chunkCount = (payload.Length + maxChunkSize - 1) / maxChunkSize;
        var packets = new List<byte[]>(chunkCount);
        int offset = 0;

        while (offset < payload.Length)
        {
            int len = Math.Min(maxChunkSize, payload.Length - offset);
            bool isLast = (offset + len) >= payload.Length;

            PacketFlags flags = baseFlags | PacketFlags.Fragmented;
            if (isLast)
                flags |= PacketFlags.LastFragment;

            packets.Add(PacketFraming.BuildPacket(type, flags, clientId, sequence, payload.Slice(offset, len)));
            offset += len;
        }

        return packets;
    }
}

/// <summary>
/// Bộ ghép mảnh theo từng kết nối TCP dựa vào cờ Fragmented và LastFragment.
/// </summary>
public sealed class PacketReassembler
{
    private readonly Dictionary<MessageType, MemoryStream> _buffers = new();

    public bool TryProcess(
        PacketHeader header,
        byte[] payload,
        out PacketHeader assembledHeader,
        out byte[] fullPayload)
    {
        if (!header.Flags.HasFlag(PacketFlags.Fragmented))
        {
            assembledHeader = header;
            fullPayload = payload;
            return true;
        }

        if (!_buffers.TryGetValue(header.Type, out var stream))
        {
            stream = new MemoryStream();
            _buffers[header.Type] = stream;
        }

        if (stream.Length + payload.Length > ProtocolConstants.MaxReassembledSize)
        {
            _buffers.Remove(header.Type);
            stream.Dispose();
            throw new InvalidDataException($"Reassembled payload for {header.Type} exceeded maximum allowed size.");
        }

        stream.Write(payload, 0, payload.Length);

        if (!header.Flags.HasFlag(PacketFlags.LastFragment))
        {
            assembledHeader = default;
            fullPayload = Array.Empty<byte>();
            return false;
        }

        fullPayload = stream.ToArray();
        _buffers.Remove(header.Type);
        stream.Dispose();

        PacketFlags cleanFlags = header.Flags & ~(PacketFlags.Fragmented | PacketFlags.LastFragment);
        assembledHeader = header with { Flags = cleanFlags, PayloadLength = (ushort)Math.Min(fullPayload.Length, ushort.MaxValue) };
        return true;
    }

    public void Clear()
    {
        foreach (var ms in _buffers.Values)
            ms.Dispose();
        _buffers.Clear();
    }
}
