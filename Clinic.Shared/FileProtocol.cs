using System.Buffers.Binary;
using System.Text.Json;

namespace Clinic.Shared;

public record FileItem(int Id, string ThoiGian, string Loai, string MoTa, string TenTep);

public record FileMsg(string Op, string Ticket = "", int Id = 0, string FileName = "",
    string Description = "", int Size = 0, string Sha256 = "", string? Error = null,
    List<FileItem>? Items = null);

// [4 byte độ dài][JSON][Size byte dữ liệu tệp]
public static class FileFrame
{
    public const int MaxFile = 20_000_000;

    public static async Task WriteAsync(Stream s, FileMsg m, byte[]? data = null)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(m);
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, json.Length);
        await s.WriteAsync(len);
        await s.WriteAsync(json);
        if (data != null) await s.WriteAsync(data);
    }

    public static async Task<(FileMsg Msg, byte[] Data)> ReadAsync(Stream s)
    {
        var len = new byte[4];
        await s.ReadExactlyAsync(len);
        int n = BinaryPrimitives.ReadInt32BigEndian(len);
        if (n <= 0 || n > 1_000_000) throw new InvalidDataException("Header sai");
        var json = new byte[n];
        await s.ReadExactlyAsync(json);
        var m = JsonSerializer.Deserialize<FileMsg>(json)!;
        if (m.Size < 0 || m.Size > MaxFile) throw new InvalidDataException("Tệp quá lớn");
        var data = new byte[m.Size];
        await s.ReadExactlyAsync(data);
        return (m, data);
    }
}