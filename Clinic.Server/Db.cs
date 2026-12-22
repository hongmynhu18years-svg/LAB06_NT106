using Clinic.Shared;
using Microsoft.Data.SqlClient;

record State(List<PatientDto> Patients, Dictionary<Guid, string> Done, int Slot, int H, int V, long Seq);

static class Db
{
    // Đổi Server=... cho đúng tên đang dùng trong SSMS (ví dụ .\SQLEXPRESS)
    const string Server = @"Server=MTHU;Integrated Security=True;TrustServerCertificate=True";
    public const string Cs = Server + ";Database=Clinic";

    public static void Init()
    {
        Run(Server, "IF DB_ID('Clinic') IS NULL CREATE DATABASE Clinic");
        Run(Cs, """
            IF OBJECT_ID('Visit') IS NULL CREATE TABLE Visit(
              VisitDate DATE, Ticket VARCHAR(8), Name NVARCHAR(100), QGroup CHAR(1), Seq BIGINT,
              Status NVARCHAR(40), ThinhLuc NVARCHAR(20), NoiSoi NVARCHAR(20),
              PRIMARY KEY(VisitDate, Ticket));
            IF OBJECT_ID('ClinicState') IS NULL CREATE TABLE ClinicState(
              Day DATE PRIMARY KEY, Slot INT, H INT, V INT, Seq BIGINT);
            IF OBJECT_ID('ProcessedRequest') IS NULL CREATE TABLE ProcessedRequest(
              RequestId UNIQUEIDENTIFIER PRIMARY KEY);
            """);
        Run(Cs, "IF COL_LENGTH('ProcessedRequest', 'Ticket') IS NULL ALTER TABLE ProcessedRequest ADD Ticket VARCHAR(8)");
    }

    static void Run(string cs, string sql)
    {
        using var con = new SqlConnection(cs);
        con.Open();
        using var cmd = new SqlCommand(sql, con);
        cmd.ExecuteNonQuery();
    }

    public static State Load()
    {
        using var con = new SqlConnection(Cs);
        con.Open();
        var patients = new List<PatientDto>();
        var done = new Dictionary<Guid, string>();
        int slot = 0, h = 0, v = 0;
        long seq = 0;

        using (var cmd = new SqlCommand("""
            SELECT Ticket, Name, QGroup, Seq, Status, ThinhLuc, NoiSoi FROM Visit
            WHERE VisitDate = CAST(GETDATE() AS DATE) ORDER BY Ticket
            """, con))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                patients.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3),
                    r.GetString(4), r.GetString(5), r.GetString(6)));

        using (var cmd = new SqlCommand(
            "SELECT Slot, H, V, Seq FROM ClinicState WHERE Day = CAST(GETDATE() AS DATE)", con))
        using (var r = cmd.ExecuteReader())
            if (r.Read()) (slot, h, v, seq) = (r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt64(3));

        using (var cmd = new SqlCommand("SELECT RequestId, ISNULL(Ticket, '') FROM ProcessedRequest", con))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) done[r.GetGuid(0)] = r.GetString(1);

        return new(patients, done, slot, h, v, seq);
    }

    // Tất cả ghi trong MỘT transaction: hoặc lưu hết, hoặc không lưu gì
    public static void Save(List<PatientDto> patients, int slot, int h, int v, long seq, Guid requestId, string ticket)
    {
        using var con = new SqlConnection(Cs);
        con.Open();
        using var tx = con.BeginTransaction();

        void Exec(string sql, params (string Name, object Value)[] args)
        {
            using var cmd = new SqlCommand(sql, con, tx);
            foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
            cmd.ExecuteNonQuery();
        }

        foreach (var p in patients)
            Exec("""
                UPDATE Visit SET QGroup=@g, Seq=@s, Status=@st, ThinhLuc=@tl, NoiSoi=@ns
                WHERE VisitDate = CAST(GETDATE() AS DATE) AND Ticket=@t;
                IF @@ROWCOUNT = 0
                  INSERT Visit VALUES(CAST(GETDATE() AS DATE), @t, @n, @g, @s, @st, @tl, @ns);
                """,
                ("@t", p.Ticket), ("@n", p.Name), ("@g", p.Group), ("@s", p.Seq),
                ("@st", p.Status), ("@tl", p.ThinhLuc), ("@ns", p.NoiSoi));

        Exec("""
            UPDATE ClinicState SET Slot=@slot, H=@h, V=@v, Seq=@seq WHERE Day = CAST(GETDATE() AS DATE);
            IF @@ROWCOUNT = 0 INSERT ClinicState VALUES(CAST(GETDATE() AS DATE), @slot, @h, @v, @seq);
            """, ("@slot", slot), ("@h", h), ("@v", v), ("@seq", seq));
        Exec("INSERT ProcessedRequest(RequestId, Ticket) VALUES(@id, @ticket)", ("@id", requestId), ("@ticket", ticket));
        tx.Commit();
    }
}