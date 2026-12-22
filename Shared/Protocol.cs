using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Shared;

public record Msg(string Action, string Json = "{}", bool Ok = true, string Error = "");

public static class Framing
{
    private const int MaxBytes = 50 * 1024 * 1024; // 50MB: đủ cho ảnh nội soi nặng, chặn cấp phát RAM lỗi

    public static async Task WriteAsync(Stream s, Msg msg, byte[]? bin = null, CancellationToken ct = default)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(msg);
        var binBytes = bin ?? Array.Empty<byte>();
        var header = new byte[4];

        BinaryPrimitives.WriteInt32BigEndian(header, jsonBytes.Length);
        await s.WriteAsync(header, ct);
        await s.WriteAsync(jsonBytes, ct);

        BinaryPrimitives.WriteInt32BigEndian(header, binBytes.Length);
        await s.WriteAsync(header, ct);
        if (binBytes.Length > 0) await s.WriteAsync(binBytes, ct);

        await s.FlushAsync(ct);
    }

    public static async Task<(Msg Msg, byte[] Bin)?> ReadAsync(Stream s, CancellationToken ct = default)
    {
        var header = new byte[4];
        try { await s.ReadExactlyAsync(header, ct); }
        catch (EndOfStreamException) { return null; } // Client đóng kết nối sạch

        int jsonLen = BinaryPrimitives.ReadInt32BigEndian(header);
        if (jsonLen <= 0 || jsonLen > MaxBytes) throw new InvalidDataException($"Bad jsonLen: {jsonLen}");
        var jsonBytes = new byte[jsonLen];
        await s.ReadExactlyAsync(jsonBytes, ct);

        await s.ReadExactlyAsync(header, ct);
        int binLen = BinaryPrimitives.ReadInt32BigEndian(header);
        if (binLen < 0 || binLen > MaxBytes) throw new InvalidDataException($"Bad binLen: {binLen}");
        var binBytes = binLen > 0 ? new byte[binLen] : Array.Empty<byte>();
        if (binLen > 0) await s.ReadExactlyAsync(binBytes, ct);

        var msg = JsonSerializer.Deserialize<Msg>(jsonBytes) ?? throw new InvalidDataException("Null msg");
        return (msg, binBytes);
    }

    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    // Tự kiểm tra đóng/mở khung với file giả 2.5MB để chắc chắn không hỏng byte (D6)
    public static async Task SelfTestAsync()
    {
        var raw = RandomNumberGenerator.GetBytes(2_500_000);
        using var ms = new MemoryStream();
        await WriteAsync(ms, new Msg("UPLOAD", "{\"visitId\":1}"), raw);
        ms.Position = 0;
        var res = await ReadAsync(ms) ?? throw new Exception("Read failed");
        if (res.Msg.Action != "UPLOAD" || Sha256Hex(res.Bin) != Sha256Hex(raw))
            throw new Exception("Framing corrupted data");
    }
}