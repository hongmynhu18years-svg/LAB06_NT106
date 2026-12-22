// Tang mang tu viet tren socket TCP.
// Mot goi tin = [4 byte do dai JSON][JSON UTF-8][8 byte do dai du lieu nhi phan][du lieu]
// Moi yeu cau mo mot ket noi moi -> may khach tu "noi lai" sau khi may chu bat lai.
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace PhongKham;

public class Request
{
    public string Op { get; set; } = "";
    public string ReqId { get; set; } = Guid.NewGuid().ToString();   // giu nguyen khi gui lai
    public int VisitId { get; set; }
    public int PatientId { get; set; }
    public int FileId { get; set; }
    public string Room { get; set; } = "";
    public string Name { get; set; } = "";
    public int BirthYear { get; set; }
    public string Phone { get; set; } = "";
    public string AppointmentTime { get; set; } = "";   // "HH:mm", rong = vang lai
    public string Text { get; set; } = "";
    public bool NextAudio { get; set; }
    public bool NextEndo { get; set; }
    public string FollowUp { get; set; } = "";
}

public class Response
{
    public bool Ok { get; set; } = true;
    public string Message { get; set; } = "";
    public List<VisitDto> Visits { get; set; } = new();
    public List<PatientDto> Patients { get; set; } = new();
    public string History { get; set; } = "";
    public List<FileDto> Files { get; set; } = new();
}

public class VisitDto
{
    public int Id { get; set; }
    public int PatientId { get; set; }
    public string Ticket { get; set; } = "";
    public string Name { get; set; } = "";
    public string Room { get; set; } = "";     // P1, P2, P3, THUOC, DONE
    public string State { get; set; } = "";    // CHO, DANG, MOI
    public string Status { get; set; } = "";
    public string Exam { get; set; } = "";     // tien do o phong 1
    public string Audio { get; set; } = "";    // tien do o phong 2
    public string Endo { get; set; } = "";     // tien do o phong 3
    public int Position { get; set; }          // thu tu du kien duoc goi (0 = khong trong hang)
}

public class PatientDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int BirthYear { get; set; }
    public string Phone { get; set; } = "";
}

public class FileDto
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public static class Net
{
    const int MaxJson = 8 * 1024 * 1024;
    public const long MaxData = 50 * 1024 * 1024;

    public static async Task WriteAsync<T>(Stream s, T message, byte[]? data, CancellationToken ct)
    {
        byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        data ??= Array.Empty<byte>();
        byte[] len4 = new byte[4], len8 = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(len4, json.Length);
        BinaryPrimitives.WriteInt64BigEndian(len8, data.Length);
        await s.WriteAsync(len4, ct);
        await s.WriteAsync(json, ct);
        await s.WriteAsync(len8, ct);
        await s.WriteAsync(data, ct);
        await s.FlushAsync(ct);
    }

    public static async Task<(T message, byte[] data)> ReadAsync<T>(Stream s, CancellationToken ct)
    {
        byte[] len4 = new byte[4], len8 = new byte[8];
        await s.ReadExactlyAsync(len4, ct);      // TCP co the tra ve tung manh -> phai doc du
        int n = BinaryPrimitives.ReadInt32BigEndian(len4);
        if (n <= 0 || n > MaxJson) throw new IOException("Goi tin khong hop le");
        byte[] json = new byte[n];
        await s.ReadExactlyAsync(json, ct);
        await s.ReadExactlyAsync(len8, ct);
        long m = BinaryPrimitives.ReadInt64BigEndian(len8);
        if (m < 0 || m > MaxData) throw new IOException("Du lieu qua lon");
        byte[] data = new byte[m];
        await s.ReadExactlyAsync(data, ct);
        return (JsonSerializer.Deserialize<T>(json)!, data);
    }

    public static async Task<(Response res, byte[] data)> CallAsync(
        string host, int port, Request req, byte[]? data = null, int timeoutSeconds = 5)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, cts.Token);
        using var stream = tcp.GetStream();
        await WriteAsync(stream, req, data, cts.Token);
        return await ReadAsync<Response>(stream, cts.Token);
    }
}
