using System.Buffers.Binary;
using WhiteboardShared.Constants;
using WhiteboardShared.Enums;

namespace WhiteboardShared.Models;

/// <summary>
/// Phần đầu cố định 8 byte của mọi gói tin TCP và UDP (Little-Endian).
/// </summary>
public readonly record struct PacketHeader(
    MessageType Type,
    PacketFlags Flags,
    ushort ClientId,
    ushort Sequence,
    ushort PayloadLength)
{
    public void WriteTo(Span<byte> destination)
    {
        if (destination.Length < ProtocolConstants.HeaderSize)
            throw new ArgumentException("Destination buffer is smaller than HeaderSize.", nameof(destination));

        destination[0] = (byte)Type;
        destination[1] = (byte)Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..4], ClientId);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[4..6], Sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[6..8], PayloadLength);
    }

    public static PacketHeader ReadFrom(ReadOnlySpan<byte> source)
    {
        if (source.Length < ProtocolConstants.HeaderSize)
            throw new ArgumentException("Source buffer is smaller than HeaderSize.", nameof(source));

        var type = (MessageType)source[0];
        var flags = (PacketFlags)source[1];
        var clientId = BinaryPrimitives.ReadUInt16LittleEndian(source[2..4]);
        var sequence = BinaryPrimitives.ReadUInt16LittleEndian(source[4..6]);
        var payloadLength = BinaryPrimitives.ReadUInt16LittleEndian(source[6..8]);

        return new PacketHeader(type, flags, clientId, sequence, payloadLength);
    }
}
