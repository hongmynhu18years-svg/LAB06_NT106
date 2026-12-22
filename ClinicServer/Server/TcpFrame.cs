using System.Buffers.Binary;
using System.Text;

namespace ClinicServer.Server;

public enum FrameType : byte
{
    Command = 1,
    Event = 2,
    Ack = 3,
    Error = 4
}

public sealed record TcpFrame(FrameType Type, string JsonPayload)
{
    public byte[] ToBytes()
    {
        byte[] body = Encoding.UTF8.GetBytes(JsonPayload);
        int totalBodyLen = 1 + body.Length;
        byte[] buffer = new byte[4 + totalBodyLen];

        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(0, 4), totalBodyLen);
        buffer[4] = (byte)Type;
        body.CopyTo(buffer.AsSpan(5));
        return buffer;
    }

    public static async Task<TcpFrame?> ReadAsync(Stream stream, CancellationToken ct)
    {
        byte[] lenBuf = new byte[4];
        if (!await ReadExactAsync(stream, lenBuf, ct)) return null;

        int bodyLen = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
        if (bodyLen <= 0 || bodyLen > 16 * 1024 * 1024)
            throw new InvalidDataException("Invalid TCP frame length.");

        byte[] bodyBuf = new byte[bodyLen];
        if (!await ReadExactAsync(stream, bodyBuf, ct)) return null;

        var type = (FrameType)bodyBuf[0];
        string json = Encoding.UTF8.GetString(bodyBuf, 1, bodyLen - 1);
        return new TcpFrame(type, json);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }
}
