using System.Buffers.Binary;
using System.Text.Json;

namespace Clinic.Shared;

public record Msg(string Type, Guid RequestId, string? Name = null, bool HasAppointment = false,
    List<PatientDto>? Patients = null, string? Error = null,
    int Room = 0, string? Ticket = null, bool OldAudio = false, bool OldEndo = false);

public record PatientDto(string Ticket, string Name, string Group, long Seq, string Status,
    string ThinhLuc = "", string NoiSoi = "");

// Khung: [4 byte độ dài][JSON]
public static class Frame
{
    public static async Task WriteAsync(Stream s, Msg m)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(m);
        var buf = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32BigEndian(buf, json.Length);
        json.CopyTo(buf, 4);
        await s.WriteAsync(buf);
    }

    public static async Task<Msg> ReadAsync(Stream s)
    {
        var len = new byte[4];
        await s.ReadExactlyAsync(len);
        int n = BinaryPrimitives.ReadInt32BigEndian(len);
        if (n <= 0 || n > 1_000_000) throw new InvalidDataException("Khung sai");
        var json = new byte[n];
        await s.ReadExactlyAsync(json);
        return JsonSerializer.Deserialize<Msg>(json)!;
    }
}