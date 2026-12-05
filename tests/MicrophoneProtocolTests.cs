using System.Buffers.Binary;
using OscumaAudioShare;

internal static class MicrophoneProtocolTests
{
    public static void Run()
    {
        // Fixtures independientes del serializador: bytes nativos KSPROPERTY,
        // seguidos de Id y Flags little endian, y la ABI C++ de 48 bytes.
        Check.That(Convert.ToHexString(MicrophoneProtocol.Property(MicrophoneProtocol.GetInfo)) ==
            "5B5E0DF38B0CD04FA073E8A4BED47D150000000001000000", "GETINFO KS property ABI changed");
        Check.That(Convert.ToHexString(MicrophoneProtocol.Property(MicrophoneProtocol.Write)) ==
            "5B5E0DF38B0CD04FA073E8A4BED47D150200000002000000", "WRITE KS property ABI changed");
        foreach (uint property in new[] { MicrophoneProtocol.Begin, MicrophoneProtocol.End })
        {
            byte[] header = MicrophoneProtocol.Property(property);
            Check.That(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16)) == property &&
                BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(20)) == 2, "Session property is not SET");
        }
        Reject<ArgumentOutOfRangeException>(() => MicrophoneProtocol.Property(4), "Unknown driver property accepted");

        byte[] info = Convert.FromHexString(
            "4F414D490100000080BB0000010000001000000080070000802500000300000008070605040302011817161514131211");
        MicrophoneDriverInfo parsed = MicrophoneProtocol.ParseInfo(info);
        Check.That(parsed.Ready && parsed.ProducerActive && parsed.UnderrunBytes == 0x0102030405060708UL &&
            parsed.DroppedBytes == 0x1112131415161718UL, "Driver information was decoded incorrectly");
        // Instalar cualquier dispositivo o recibir cualquier respuesta no basta:
        // la firma, versión y formato exactos deben coincidir antes de usarlo.
        foreach (int offset in new[] { 0, 4, 8, 12, 16, 20, 24 })
        {
            byte[] wrong = (byte[])info.Clone(); wrong[offset] ^= 1;
            Reject<InvalidDataException>(() => MicrophoneProtocol.ParseInfo(wrong), "Incompatible driver ABI accepted at " + offset);
        }
        byte[] unknownFlags = (byte[])info.Clone(); unknownFlags[28] = 4;
        Reject<InvalidDataException>(() => MicrophoneProtocol.ParseInfo(unknownFlags), "Unknown driver capabilities accepted");
        foreach (int length in new[] { 0, 47, 49 })
            Reject<InvalidDataException>(() => MicrophoneProtocol.ParseInfo(new byte[length]), "Wrong-sized GETINFO accepted");
        byte[] notReady = (byte[])info.Clone(); notReady[28] = 0;
        Check.That(!MicrophoneProtocol.ParseInfo(notReady).Ready, "Unready driver advertised as ready");

        const ulong token = 0x0102030405060708UL;
        Check.That(Convert.ToHexString(MicrophoneProtocol.Session(token)) ==
            "4F414D49010000000807060504030201", "Producer session ABI changed");
        Check.That(Convert.ToHexString(MicrophoneProtocol.Pcm(token, new byte[] { 0x34, 0x12 })) ==
            "4F414D4901000000080706050403020102000000000000003412", "PCM property ABI changed");
        byte[] maximum = MicrophoneProtocol.Pcm(token, new byte[1920]);
        Check.That(maximum.Length == 1944 && BinaryPrimitives.ReadUInt32LittleEndian(maximum.AsSpan(16)) == 1920 &&
            BinaryPrimitives.ReadUInt32LittleEndian(maximum.AsSpan(20)) == 0, "PCM maximum or reserved field is wrong");
        Reject<ArgumentOutOfRangeException>(() => MicrophoneProtocol.Session(0), "Empty producer session accepted");
        Reject<ArgumentOutOfRangeException>(() => MicrophoneProtocol.Pcm(0, new byte[2]), "PCM without producer session accepted");
        foreach (int length in new[] { 0, 1, 3, 1919, 1921, 1922 })
            Reject<ArgumentException>(() => MicrophoneProtocol.Pcm(token, new byte[length]), "Invalid PCM length accepted: " + length);

        Console.WriteLine("PASS integrated microphone KS ABI, driver capability checks and bounded PCM packets");
    }

    private static void Reject<T>(Action action, string reason) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception(reason);
    }
}
