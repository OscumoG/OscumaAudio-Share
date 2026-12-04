using System.Buffers.Binary;

namespace OscumaAudioShare;

// Contrato binario compartido con drivers/windows/src/OscumaMicProtocol.h.
// No depende de Windows: las pruebas comparan los bytes exactos de esta ABI.
internal static class MicrophoneProtocol
{
    public static readonly Guid PropertySet = new("f30d5e5b-0c8b-4fd0-a073-e8a4bed47d15");
    public const string HardwareId = @"ROOT\OSCUMAAUDIO_MICROPHONE";
    public const uint Magic = 0x494D414F, Version = 1;
    public const uint GetInfo = 0, Begin = 1, Write = 2, End = 3;
    public const uint PropertyGet = 1, PropertySetFlag = 2;
    public const int InfoBytes = 48, SessionBytes = 16, WriteHeaderBytes = 24;
    public const int SampleRate = 48000, Channels = 1, BitsPerSample = 16;
    public const int MaxPcmBytes = 1920, RingBytes = 9600;
    public const uint ReadyFlag = 1, ProducerActiveFlag = 2;

    public static byte[] Property(uint id)
    {
        if (id > End) throw new ArgumentOutOfRangeException(nameof(id));
        byte[] bytes = new byte[24]; // KSPROPERTY: GUID, ULONG Id, ULONG Flags.
        PropertySet.TryWriteBytes(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), id);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), id == GetInfo ? PropertyGet : PropertySetFlag);
        return bytes;
    }

    public static MicrophoneDriverInfo ParseInfo(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != InfoBytes)
            throw new InvalidDataException("El controlador de micrófono devolvió una respuesta incompleta.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
            throw new InvalidDataException("El dispositivo no reconoce el protocolo de micrófono de OscumaAudio.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != Version)
            throw new InvalidDataException("La versión del controlador de micrófono no es compatible con esta aplicación.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != SampleRate ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]) != Channels ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]) != BitsPerSample ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[20..]) != MaxPcmBytes ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]) != RingBytes)
            throw new InvalidDataException("El controlador de micrófono no admite el formato esperado: PCM de 48 kHz, mono, 16 bits.");
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes[28..]);
        if ((flags & ~(ReadyFlag | ProducerActiveFlag)) != 0)
            throw new InvalidDataException("El controlador de micrófono anunció funciones de una versión desconocida.");
        return new MicrophoneDriverInfo((flags & ReadyFlag) != 0, (flags & ProducerActiveFlag) != 0,
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[32..]), BinaryPrimitives.ReadUInt64LittleEndian(bytes[40..]));
    }

    public static byte[] Session(ulong sessionToken)
    {
        if (sessionToken == 0) throw new ArgumentOutOfRangeException(nameof(sessionToken));
        byte[] bytes = new byte[SessionBytes];
        WriteSession(bytes, sessionToken);
        return bytes;
    }

    public static byte[] Pcm(ulong sessionToken, ReadOnlySpan<byte> pcm)
    {
        if (sessionToken == 0) throw new ArgumentOutOfRangeException(nameof(sessionToken));
        if (pcm.Length < 2 || pcm.Length > MaxPcmBytes || pcm.Length % 2 != 0)
            throw new ArgumentException("El micrófono requiere de 1 a 960 muestras PCM de 16 bits por bloque.", nameof(pcm));
        byte[] bytes = new byte[WriteHeaderBytes + pcm.Length];
        WriteSession(bytes, sessionToken);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), (uint)pcm.Length);
        // Offset 20 contiene el campo reservado, siempre cero.
        pcm.CopyTo(bytes.AsSpan(WriteHeaderBytes));
        return bytes;
    }

    private static void WriteSession(Span<byte> bytes, ulong sessionToken)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], Version);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], sessionToken);
    }
}

internal readonly record struct MicrophoneDriverInfo(bool Ready, bool ProducerActive, ulong UnderrunBytes, ulong DroppedBytes);
