using System.Buffers.Binary;

namespace OscumaAudioShare;

internal static class Protocol
{
    public const byte Mic = 1, Desktop = 2, Flags = 3, Auth = 4, Ack = 5;
    public const byte AuthCapabilities = 6, AckCapabilities = 7, Ping = 8, Pong = 9;
    public const byte MicOpus = 10, DesktopOpus = 11;
    public const int TelemetryCapability = 1, OpusCapability = 2;
    public const int MicBytes = 1920, DesktopBytes = 3840, DefaultPort = 49821;
    public const int MicFlag = 1, DesktopFlag = 2;

    private static void Validate(byte kind, int length)
    {
        bool valid = kind switch
        {
            Mic => length > 0 && length <= MicBytes && length % 2 == 0,
            Desktop => length > 0 && length <= DesktopBytes && length % 4 == 0,
            Flags => length == 1,
            Auth => length == 32,
            Ack => length == 0,
            AuthCapabilities => length == 36,
            AckCapabilities => length == 4,
            Ping or Pong => length == 8,
            MicOpus or DesktopOpus => length is >= 9 and <= 1283,
            _ => false
        };
        if (!valid) throw new InvalidDataException("Trama OAS1 inválida");
    }

    public static async Task WriteAsync(Stream stream, byte kind, byte[] payload, CancellationToken ct)
    {
        Validate(kind, payload.Length);
        if (kind == Flags && (payload[0] & ~3) != 0) throw new InvalidDataException("Máscara inválida");
        byte[] packet = new byte[5 + payload.Length];
        packet[0] = kind;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1, 4), payload.Length);
        payload.CopyTo(packet, 5);
        await stream.WriteAsync(packet.AsMemory(), ct);
    }

    public static async Task<(byte Kind, byte[] Payload)> ReadAsync(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[5];
        await stream.ReadExactlyAsync(header.AsMemory(), ct);
        int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1, 4));
        Validate(header[0], length);
        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body.AsMemory(), ct);
        if (header[0] == Flags && (body[0] & ~3) != 0) throw new InvalidDataException("Máscara inválida");
        return (header[0], body);
    }
}
