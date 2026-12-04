using OscumaAudioShare;

using var stream = new MemoryStream();
await Protocol.WriteAsync(stream, Protocol.Flags, new byte[]{3}, default);
await Protocol.WriteAsync(stream, Protocol.Mic, new byte[]{0x12,0x34}, default);
if (Convert.ToHexString(stream.ToArray()) != "03000000010301000000021234")
    throw new Exception("Incorrect wire bytes");
stream.Position = 0;
var a = await Protocol.ReadAsync(stream,default);
var b = await Protocol.ReadAsync(stream,default);
if (a.Kind != 3 || a.Payload[0] != 3 || b.Kind != 1 || b.Payload[1] != 0x34)
    throw new Exception("Incorrect decoded frames");
try {
    await Protocol.ReadAsync(new MemoryStream(new byte[]{2,0x7f,0xff,0xff,0xff}),default);
    throw new Exception("Oversized payload accepted");
} catch (InvalidDataException) { }
Console.WriteLine("Protocol smoke tests passed.");
