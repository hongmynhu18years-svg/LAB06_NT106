using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Clinic.Shared;
using Microsoft.Data.SqlClient;

static class FileService
{
    static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Files");

    public static async Task RunAsync()
    {
        Directory.CreateDirectory(Folder);
        using (var con = Open())
        using (var cmd = new SqlCommand("""
            IF OBJECT_ID('ResultFile') IS NULL CREATE TABLE ResultFile(
              Id INT IDENTITY PRIMARY KEY, PatientName NVARCHAR(100), Loai NVARCHAR(20),
              MoTa NVARCHAR(500), TenTep NVARCHAR(200), StoredPath NVARCHAR(400),
              Sha256 CHAR(64), PerformedAt DATETIME2 DEFAULT SYSDATETIME());
            """, con))
            cmd.ExecuteNonQuery();

        var listener = new TcpListener(IPAddress.Any, 5001);
        listener.Start();
        Console.WriteLine("Nhan tep o cong 5001, luu tai " + Folder);
        while (true) _ = HandleAsync(await listener.AcceptTcpClientAsync());
    }

    static SqlConnection Open()
    {
        var con = new SqlConnection(Db.Cs);
        con.Open();
        return con;
    }

    static SqlCommand Command(SqlConnection con, string sql, params (string Name, object Value)[] args)
    {
        var cmd = new SqlCommand(sql, con);
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    static async Task HandleAsync(TcpClient tcp)
    {
        using var _ = tcp;
        try
        {
            var s = tcp.GetStream();
            var (m, data) = await FileFrame.ReadAsync(s).WaitAsync(TimeSpan.FromSeconds(60));
            if (m.Op == "upload") await FileFrame.WriteAsync(s, await UploadAsync(m, data));
            else if (m.Op == "history") await FileFrame.WriteAsync(s, History(m.Ticket));
            else if (m.Op == "download") await DownloadAsync(s, m.Id);
        }
        catch (Exception ex) { Console.WriteLine("Loi truyen tep: " + ex.Message); }
    }

    // Tìm bệnh nhân theo số phiếu hôm nay
    static (string Name, string Status)? Find(SqlConnection con, string ticket)
    {
        using var cmd = Command(con,
            "SELECT Name, Status FROM Visit WHERE VisitDate = CAST(GETDATE() AS DATE) AND Ticket=@t",
            ("@t", ticket));
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1)) : null;
    }

    static async Task<FileMsg> UploadAsync(FileMsg m, byte[] data)
    {
        if (Convert.ToHexString(SHA256.HashData(data)) != m.Sha256)
            return new("result", Error: "Sai mã băm, tệp bị hỏng khi truyền");
        using var con = Open();
        var patient = Find(con, m.Ticket);
        var type = patient?.Status switch
        {
            "Đang ở phòng 2" => "Thính lực",
            "Đang ở phòng 3" => "Nội soi",
            _ => null
        };
        if (type == null) return new("result", Error: "Bệnh nhân không đang ở phòng 2 hoặc 3");

        var name = Path.GetFileName(m.FileName);
        var path = Path.Combine(Folder, Guid.NewGuid() + Path.GetExtension(name));
        await File.WriteAllBytesAsync(path, data);
        using var cmd = Command(con, """
            INSERT ResultFile(PatientName, Loai, MoTa, TenTep, StoredPath, Sha256)
            VALUES(@p, @l, @m, @t, @s, @h)
            """, ("@p", patient!.Value.Name), ("@l", type), ("@m", m.Description),
            ("@t", name), ("@s", path), ("@h", m.Sha256));
        cmd.ExecuteNonQuery();
        return new("result");
    }

    static FileMsg History(string ticket)
    {
        using var con = Open();
        var patient = Find(con, ticket);
        if (patient == null) return new("result", Error: "Không tìm thấy bệnh nhân");
        var items = new List<FileItem>();
        using var cmd = Command(con, """
            SELECT Id, CONVERT(NVARCHAR(16), PerformedAt, 120), Loai, MoTa, TenTep
            FROM ResultFile WHERE PatientName=@p ORDER BY PerformedAt DESC
            """, ("@p", patient.Value.Name));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            items.Add(new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        return new("result", Items: items);
    }

    static async Task DownloadAsync(Stream s, int id)
    {
        string path = "", hash = "";
        using (var con = Open())
        using (var cmd = Command(con, "SELECT StoredPath, Sha256 FROM ResultFile WHERE Id=@id", ("@id", id)))
        using (var r = cmd.ExecuteReader())
            if (r.Read()) (path, hash) = (r.GetString(0), r.GetString(1));

        if (!File.Exists(path))
        {
            await FileFrame.WriteAsync(s, new("result", Error: "Không tìm thấy tệp"));
            return;
        }
        var data = await File.ReadAllBytesAsync(path);
        await FileFrame.WriteAsync(s, new("result", Size: data.Length, Sha256: hash), data);
    }
}