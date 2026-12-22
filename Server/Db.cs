using System.Text.Json;
using Microsoft.Data.Sqlite;
using Shared;

namespace Server;

public sealed class ClinicDb
{
    private readonly string _connStr;
    private readonly string _uploadDir;
    private readonly SemaphoreSlim _dbLock = new(1, 1); // Tuần tự hóa transaction SQLite, tránh SQLITE_BUSY khi 2 quầy spam D5
    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };

    private const string VisitCols =
        "v.Id, v.PatientId, p.Name, v.QueueNumber, v.VisitType, v.Status, " +
        "v.HasHearingDone, v.HasEndoscopyDone, v.CreatedAt, v.ReturnedAt, v.UpdatedAt";

    public ClinicDb(string dbPath, string uploadDir)
    {
        _uploadDir = Path.GetFullPath(uploadDir);
        Directory.CreateDirectory(_uploadDir);
        _connStr = new SqliteConnectionStringBuilder { DataSource = dbPath, DefaultTimeout = 10 }.ToString();
        Init();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connStr);
        c.Open();
        return c;
    }

    private void Init()
    {
        using var c = Open();
        Exec(c, null, "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;");
        Exec(c, null, """
            CREATE TABLE IF NOT EXISTS AppState(
                Key TEXT PRIMARY KEY,
                Value INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO AppState(Key, Value) VALUES ('appt_streak', 0), ('last_was_return', 0);

            CREATE TABLE IF NOT EXISTS Patients(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Phone TEXT NOT NULL DEFAULT ''
            );

            CREATE TABLE IF NOT EXISTS Visits(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                PatientId INTEGER NOT NULL REFERENCES Patients(Id),
                IdempotencyKey TEXT NOT NULL UNIQUE,
                QueueNumber INTEGER NOT NULL UNIQUE,
                VisitType TEXT NOT NULL CHECK(VisitType IN ('APPT','WALKIN')),
                Status TEXT NOT NULL CHECK(Status IN ('WAIT_P1','IN_P1','WAIT_P2','IN_P2','WAIT_P3','IN_P3','WAIT_P1_RETURN','WAIT_PHARMACY','READY_PHARMACY','DONE')),
                HasHearingDone INTEGER NOT NULL DEFAULT 0,
                HasEndoscopyDone INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                ReturnedAt TEXT NOT NULL DEFAULT '',
                UpdatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Records(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                VisitId INTEGER NOT NULL REFERENCES Visits(Id),
                Type TEXT NOT NULL CHECK(Type IN ('P2','P3')),
                Description TEXT NOT NULL DEFAULT '',
                FileName TEXT NOT NULL DEFAULT '',
                FilePath TEXT NOT NULL,
                Sha256 TEXT NOT NULL,
                FileSize INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Prescriptions(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                VisitId INTEGER NOT NULL REFERENCES Visits(Id),
                Content TEXT NOT NULL,
                NextVisitOrder TEXT NOT NULL DEFAULT '',
                RevisitDate TEXT NOT NULL DEFAULT '',
                NextOrderUsed INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            """);
    }

    public async Task<(Msg Msg, byte[] Bin)> HandleAsync(Msg req, byte[] bin)
    {
        try
        {
            var json = string.IsNullOrWhiteSpace(req.Json) ? "{}" : req.Json;
            return req.Action switch
            {
                "PING" => (new Msg("PING", "{}"), Array.Empty<byte>()),
                "REGISTER" => (await RegisterAsync(Parse<RegisterReq>(json)), Array.Empty<byte>()),
                "CALL_NEXT" => (await CallNextAsync(Parse<CallNextReq>(json)), Array.Empty<byte>()),
                "ORDER_TEST" => (await OrderTestAsync(Parse<OrderTestReq>(json)), Array.Empty<byte>()),
                "UPLOAD_RESULT" => (await UploadResultAsync(Parse<UploadResultReq>(json), bin), Array.Empty<byte>()),
                "PRESCRIBE" => (await PrescribeAsync(Parse<PrescribeReq>(json)), Array.Empty<byte>()),
                "DISPENSE" => (await DispenseAsync(Parse<VisitIdReq>(json)), Array.Empty<byte>()),
                "GET_STATE" => (await GetStateAsync(), Array.Empty<byte>()),
                "GET_HISTORY" => (await GetHistoryAsync(Parse<IdReq>(json).Id), Array.Empty<byte>()),
                "GET_FILE" => await GetFileAsync(Parse<IdReq>(json).Id),
                _ => (Fail(req.Action, $"Lệnh không hỗ trợ: {req.Action}"), Array.Empty<byte>())
            };
        }
        catch (Exception ex)
        {
            return (Fail(req.Action, ex.Message), Array.Empty<byte>());
        }
    }

    private async Task<Msg> RegisterAsync(RegisterReq r)
    {
        if (string.IsNullOrWhiteSpace(r.IdempotencyKey)) return Fail("REGISTER", "Thiếu IdempotencyKey.");
        var visitType = r.VisitType == "APPT" ? "APPT" : "WALKIN";

        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "PRAGMA foreign_keys=ON; BEGIN IMMEDIATE;");
            try
            {
                // D5: kiểm tra khóa idempotency trước khi tạo Patient/Visit để bấm lại 3 lần chỉ ra đúng 1 số
                RegisterRes? existing = null;
                using (var cmd = Cmd(c, "SELECT Id, PatientId, QueueNumber, Status FROM Visits WHERE IdempotencyKey=$k", ("$k", r.IdempotencyKey)))
                using (var rd = cmd.ExecuteReader())
                    if (rd.Read()) existing = new RegisterRes(rd.GetInt64(0), rd.GetInt64(1), rd.GetInt32(2), rd.GetString(3), true);

                if (existing is not null)
                {
                    Exec(c, null, "COMMIT;");
                    return Ok("REGISTER", existing);
                }

                long pid = r.PatientId;
                if (pid <= 0)
                {
                    if (string.IsNullOrWhiteSpace(r.Name)) { Exec(c, null, "ROLLBACK;"); return Fail("REGISTER", "Tên bệnh nhân không được trống."); }
                    pid = Convert.ToInt64(Scalar(c,
                        "INSERT INTO Patients(Name, Phone) VALUES ($n, $p); SELECT last_insert_rowid();",
                        ("$n", r.Name.Trim()), ("$p", (r.Phone ?? "").Trim())));
                }
                else if (Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM Patients WHERE Id=$id", ("$id", pid))) == 0)
                {
                    Exec(c, null, "ROLLBACK;");
                    return Fail("REGISTER", $"Không tìm thấy bệnh nhân Id={pid}.");
                }

                // D3: nếu toa cũ còn chỉ định chưa thực hiện -> vào thẳng P2 hoặc P3
                (long RxId, string Order)? pending = null;
                using (var cmd = Cmd(c, """
                    SELECT pr.Id, pr.NextVisitOrder
                    FROM Prescriptions pr
                    JOIN Visits v ON v.Id = pr.VisitId
                    WHERE v.PatientId = $pid AND pr.NextOrderUsed = 0 AND pr.NextVisitOrder IN ('P2','P3')
                    ORDER BY pr.Id DESC LIMIT 1
                    """, ("$pid", pid)))
                using (var rd = cmd.ExecuteReader())
                    if (rd.Read()) pending = (rd.GetInt64(0), rd.GetString(1));

                string status = "WAIT_P1";
                if (pending is not null)
                {
                    status = pending.Value.Order == "P2" ? "WAIT_P2" : "WAIT_P3";
                    Exec(c, null, "UPDATE Prescriptions SET NextOrderUsed=1 WHERE Id=$id", ("$id", pending.Value.RxId));
                }

                int qNum = Convert.ToInt32(Scalar(c, "SELECT COALESCE(MAX(QueueNumber), 0) + 1 FROM Visits"));
                string now = Now();
                long vid = Convert.ToInt64(Scalar(c, """
                    INSERT INTO Visits(PatientId, IdempotencyKey, QueueNumber, VisitType, Status, CreatedAt, ReturnedAt, UpdatedAt)
                    VALUES ($pid, $k, $q, $t, $s, $now, '', $now);
                    SELECT last_insert_rowid();
                    """, ("$pid", pid), ("$k", r.IdempotencyKey), ("$q", qNum), ("$t", visitType), ("$s", status), ("$now", now)));

                Exec(c, null, "COMMIT;");
                return Ok("REGISTER", new RegisterRes(vid, pid, qNum, status, false));
            }
            catch { Exec(c, null, "ROLLBACK;"); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> CallNextAsync(CallNextReq r)
    {
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "BEGIN IMMEDIATE;");
            try
            {
                VisitDto? picked = null;
                if (r.Room == "P1")
                {
                    var visits = ReadAllVisits(c);
                    var (streak, lastRet) = ReadState(c);
                    var returns = visits.Where(v => v.Status == "WAIT_P1_RETURN").OrderBy(v => v.ReturnedAt).ThenBy(v => v.Id).ToList();
                    var appts = visits.Where(v => v.Status == "WAIT_P1" && v.VisitType == "APPT").OrderBy(v => v.QueueNumber).ToList();
                    var walkins = visits.Where(v => v.Status == "WAIT_P1" && v.VisitType == "WALKIN").OrderBy(v => v.QueueNumber).ToList();

                    var (p, newStreak, newLastRet) = PickNextP1(returns, appts, walkins, streak, lastRet);
                    if (p is not null)
                    {
                        Exec(c, null, "UPDATE Visits SET Status='IN_P1', UpdatedAt=$now WHERE Id=$id", ("$now", Now()), ("$id", p.Id));
                        Exec(c, null, "UPDATE AppState SET Value=$v WHERE Key='appt_streak'", ("$v", newStreak));
                        Exec(c, null, "UPDATE AppState SET Value=$v WHERE Key='last_was_return'", ("$v", newLastRet ? 1 : 0));
                        picked = p with { Status = "IN_P1" };
                    }
                }
                else
                {
                    (string waitSt, string nextSt) = r.Room switch
                    {
                        "P2" => ("WAIT_P2", "IN_P2"),
                        "P3" => ("WAIT_P3", "IN_P3"),
                        "P4" => ("WAIT_PHARMACY", "READY_PHARMACY"),
                        _ => ("", "")
                    };
                    if (waitSt == "") { Exec(c, null, "ROLLBACK;"); return Fail("CALL_NEXT", $"Phòng không hợp lệ: {r.Room}"); }

                    using (var cmd = Cmd(c, $"SELECT {VisitCols} FROM Visits v JOIN Patients p ON p.Id=v.PatientId WHERE v.Status=$w ORDER BY v.UpdatedAt ASC, v.Id ASC LIMIT 1", ("$w", waitSt)))
                    using (var rd = cmd.ExecuteReader())
                        if (rd.Read()) picked = ReadVisit(rd);

                    if (picked is not null)
                    {
                        Exec(c, null, "UPDATE Visits SET Status=$s, UpdatedAt=$now WHERE Id=$id", ("$s", nextSt), ("$now", Now()), ("$id", picked.Id));
                        picked = picked with { Status = nextSt };
                    }
                }

                Exec(c, null, "COMMIT;");
                return Ok("CALL_NEXT", picked);
            }
            catch { Exec(c, null, "ROLLBACK;"); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> OrderTestAsync(OrderTestReq r)
    {
        if (r.Room is not ("P2" or "P3")) return Fail("ORDER_TEST", "Chỉ định chỉ được là P2 hoặc P3.");

        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "BEGIN IMMEDIATE;");
            try
            {
                VisitDto? v = ReadOneVisit(c, r.VisitId);
                if (v is null) { Exec(c, null, "ROLLBACK;"); return Fail("ORDER_TEST", "Không tìm thấy lượt khám."); }
                if (v.Status != "IN_P1") { Exec(c, null, "ROLLBACK;"); return Fail("ORDER_TEST", $"Từ chối: bệnh nhân đang ở '{Labels.StatusText(v.Status)}', không ở Phòng 1."); }
                if (r.Room == "P2" && v.HasHearingDone) { Exec(c, null, "ROLLBACK;"); return Fail("ORDER_TEST", "Từ chối: bệnh nhân đã đo thính lực trong lần khám này rồi."); }
                if (r.Room == "P3" && v.HasEndoscopyDone) { Exec(c, null, "ROLLBACK;"); return Fail("ORDER_TEST", "Từ chối: bệnh nhân đã nội soi trong lần khám này rồi."); }

                string nextSt = r.Room == "P2" ? "WAIT_P2" : "WAIT_P3";
                Exec(c, null, "UPDATE Visits SET Status=$s, UpdatedAt=$now WHERE Id=$id", ("$s", nextSt), ("$now", Now()), ("$id", r.VisitId));
                Exec(c, null, "COMMIT;");
                return Ok("ORDER_TEST", v with { Status = nextSt });
            }
            catch { Exec(c, null, "ROLLBACK;"); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> UploadResultAsync(UploadResultReq r, byte[] bin)
    {
        if (r.Type is not ("P2" or "P3")) return Fail("UPLOAD_RESULT", "Loại kết quả phải là P2 hoặc P3.");
        if (bin.Length == 0) return Fail("UPLOAD_RESULT", "Chưa chọn file kết quả.");

        // Kiểm tra trạng thái nhanh trước khi ghi ổ cứng
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            var v = ReadOneVisit(c, r.VisitId);
            if (v is null) return Fail("UPLOAD_RESULT", "Không tìm thấy lượt khám.");
            bool valid = (r.Type == "P2" && v.Status is "WAIT_P2" or "IN_P2") || (r.Type == "P3" && v.Status is "WAIT_P3" or "IN_P3");
            if (!valid) return Fail("UPLOAD_RESULT", $"Trạng thái hiện tại '{Labels.StatusText(v.Status)}' không khớp {r.Type}.");
        }
        finally { _dbLock.Release(); }

        // D6: ghi file & băm SHA-256 NGOÀI _dbLock để không chặn bác sĩ P1 gọi số
        var ext = Path.GetExtension(r.FileName ?? "").ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp" or ".pdf")) ext = ".bin";
        var savedPath = Path.Combine(_uploadDir, $"v{r.VisitId}_{r.Type}_{Guid.NewGuid():N}{ext}");
        var sha = Framing.Sha256Hex(bin);
        await File.WriteAllBytesAsync(savedPath, bin);

        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "BEGIN IMMEDIATE;");
            try
            {
                string now = Now();
                long recId = Convert.ToInt64(Scalar(c, """
                    INSERT INTO Records(VisitId, Type, Description, FileName, FilePath, Sha256, FileSize, CreatedAt)
                    VALUES ($vid, $t, $d, $fn, $fp, $sha, $sz, $now);
                    SELECT last_insert_rowid();
                    """, ("$vid", r.VisitId), ("$t", r.Type), ("$d", r.Description ?? ""),
                    ("$fn", Path.GetFileName(r.FileName ?? $"result{ext}")), ("$fp", savedPath),
                    ("$sha", sha), ("$sz", bin.LongLength), ("$now", now)));

                string doneCol = r.Type == "P2" ? "HasHearingDone" : "HasEndoscopyDone";
                Exec(c, null, $"UPDATE Visits SET {doneCol}=1, Status='WAIT_P1_RETURN', ReturnedAt=$now, UpdatedAt=$now WHERE Id=$id",
                    ("$now", now), ("$id", r.VisitId));

                Exec(c, null, "COMMIT;");
                return Ok("UPLOAD_RESULT", new UploadResultRes(recId, sha, savedPath, "WAIT_P1_RETURN"));
            }
            catch { Exec(c, null, "ROLLBACK;"); File.Delete(savedPath); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> PrescribeAsync(PrescribeReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Content)) return Fail("PRESCRIBE", "Nội dung toa thuốc không được trống.");
        var nextOrder = r.NextVisitOrder is "P2" or "P3" ? r.NextVisitOrder : "";

        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "BEGIN IMMEDIATE;");
            try
            {
                var v = ReadOneVisit(c, r.VisitId);
                if (v is null) { Exec(c, null, "ROLLBACK;"); return Fail("PRESCRIBE", "Không tìm thấy lượt khám."); }
                if (v.Status != "IN_P1") { Exec(c, null, "ROLLBACK;"); return Fail("PRESCRIBE", $"Từ chối: bệnh nhân đang ở '{Labels.StatusText(v.Status)}', không ở Phòng 1."); }

                string now = Now();
                Exec(c, null, """
                    INSERT INTO Prescriptions(VisitId, Content, NextVisitOrder, RevisitDate, NextOrderUsed, CreatedAt)
                    VALUES ($vid, $ct, $no, $rd, 0, $now);
                    """, ("$vid", r.VisitId), ("$ct", r.Content.Trim()), ("$no", nextOrder), ("$rd", (r.RevisitDate ?? "").Trim()), ("$now", now));

                Exec(c, null, "UPDATE Visits SET Status='WAIT_PHARMACY', UpdatedAt=$now WHERE Id=$id", ("$now", now), ("$id", r.VisitId));
                Exec(c, null, "COMMIT;");
                return Ok("PRESCRIBE", v with { Status = "WAIT_PHARMACY" });
            }
            catch { Exec(c, null, "ROLLBACK;"); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> DispenseAsync(VisitIdReq r)
    {
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            Exec(c, null, "BEGIN IMMEDIATE;");
            try
            {
                var v = ReadOneVisit(c, r.VisitId);
                if (v is null) { Exec(c, null, "ROLLBACK;"); return Fail("DISPENSE", "Không tìm thấy lượt khám."); }
                long rxCount = Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM Prescriptions WHERE VisitId=$id", ("$id", r.VisitId)));
                if (rxCount == 0) { Exec(c, null, "ROLLBACK;"); return Fail("DISPENSE", "Từ chối phát thuốc: bệnh nhân chưa có toa thuốc."); }
                if (v.Status == "DONE") { Exec(c, null, "ROLLBACK;"); return Fail("DISPENSE", "Bệnh nhân đã nhận thuốc rồi."); }

                Exec(c, null, "UPDATE Visits SET Status='DONE', UpdatedAt=$now WHERE Id=$id", ("$now", Now()), ("$id", r.VisitId));
                Exec(c, null, "COMMIT;");
                return Ok("DISPENSE", v with { Status = "DONE" });
            }
            catch { Exec(c, null, "ROLLBACK;"); throw; }
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> GetStateAsync()
    {
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            var visits = ReadAllVisits(c);
            var (streak, lastRet) = ReadState(c);
            var posMap = SimulateP1Positions(visits, streak, lastRet);
            visits = visits.Select(v => posMap.TryGetValue(v.Id, out int pos) ? v with { P1Position = pos } : v).ToList();

            var patients = new List<PatientDto>();
            // shortcut: giới hạn 500 BN cho gọn demo, thêm phân trang nếu dùng thật
            using var cmd = Cmd(c, "SELECT Id, Name, Phone FROM Patients ORDER BY Id DESC LIMIT 500");
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) patients.Add(new PatientDto(rd.GetInt64(0), rd.GetString(1), rd.GetString(2)));

            return Ok("GET_STATE", new StateRes(visits, patients, streak, lastRet));
        }
        finally { _dbLock.Release(); }
    }

    private async Task<Msg> GetHistoryAsync(long patientId)
    {
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            PatientDto? pt = null;
            using (var cmd = Cmd(c, "SELECT Id, Name, Phone FROM Patients WHERE Id=$id", ("$id", patientId)))
            using (var rd = cmd.ExecuteReader())
                if (rd.Read()) pt = new PatientDto(rd.GetInt64(0), rd.GetString(1), rd.GetString(2));
            if (pt is null) return Fail("GET_HISTORY", "Không tìm thấy bệnh nhân.");

            var visits = new List<VisitDto>();
            using (var cmd = Cmd(c, $"SELECT {VisitCols} FROM Visits v JOIN Patients p ON p.Id=v.PatientId WHERE v.PatientId=$id ORDER BY v.Id DESC", ("$id", patientId)))
            using (var rd = cmd.ExecuteReader())
                while (rd.Read()) visits.Add(ReadVisit(rd));

            var records = new List<RecordDto>();
            using (var cmd = Cmd(c, """
                SELECT r.Id, r.VisitId, r.Type, r.Description, r.FileName, r.Sha256, r.FileSize, r.CreatedAt
                FROM Records r JOIN Visits v ON v.Id=r.VisitId WHERE v.PatientId=$id ORDER BY r.Id DESC
                """, ("$id", patientId)))
            using (var rd = cmd.ExecuteReader())
                while (rd.Read()) records.Add(new RecordDto(rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), rd.GetString(3), rd.GetString(4), rd.GetString(5), rd.GetInt64(6), rd.GetString(7)));

            var rxs = new List<PrescriptionDto>();
            using (var cmd = Cmd(c, """
                SELECT pr.Id, pr.VisitId, pr.Content, pr.NextVisitOrder, pr.RevisitDate, pr.NextOrderUsed, pr.CreatedAt
                FROM Prescriptions pr JOIN Visits v ON v.Id=pr.VisitId WHERE v.PatientId=$id ORDER BY pr.Id DESC
                """, ("$id", patientId)))
            using (var rd = cmd.ExecuteReader())
                while (rd.Read()) rxs.Add(new PrescriptionDto(rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), rd.GetString(3), rd.GetString(4), rd.GetInt32(5) != 0, rd.GetString(6)));

            return Ok("GET_HISTORY", new HistoryRes(pt, visits, records, rxs));
        }
        finally { _dbLock.Release(); }
    }

    private async Task<(Msg, byte[])> GetFileAsync(long recordId)
    {
        string path, fileName, sha;
        await _dbLock.WaitAsync();
        try
        {
            using var c = Open();
            using var cmd = Cmd(c, "SELECT FilePath, FileName, Sha256 FROM Records WHERE Id=$id", ("$id", recordId));
            using var rd = cmd.ExecuteReader();
            if (!rd.Read()) return (Fail("GET_FILE", "Không tìm thấy file."), Array.Empty<byte>());
            path = rd.GetString(0); fileName = rd.GetString(1); sha = rd.GetString(2);
        }
        finally { _dbLock.Release(); }

        var full = Path.GetFullPath(path);
        if (!full.StartsWith(_uploadDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            return (Fail("GET_FILE", "File không tồn tại trên máy chủ."), Array.Empty<byte>());

        var bytes = await File.ReadAllBytesAsync(full);
        return (Ok("GET_FILE", new { fileName, sha }), bytes);
    }

    // Luật D1 (2 Hẹn : 1 Vãng lai) + D2 (1 Quay lại : 1 Mới), dùng chung cho CALL_NEXT và tính vị trí chờ
    private static (VisitDto? Pick, int NewStreak, bool NewLastWasReturn) PickNextP1(
        List<VisitDto> returns, List<VisitDto> appts, List<VisitDto> walkins, int apptStreak, bool lastWasReturn)
    {
        bool hasRet = returns.Count > 0;
        bool hasNew = appts.Count > 0 || walkins.Count > 0;
        if (!hasRet && !hasNew) return (null, apptStreak, lastWasReturn);

        if (hasRet && (!hasNew || !lastWasReturn))
        {
            var p = returns[0];
            returns.RemoveAt(0);
            return (p, apptStreak, true);
        }

        VisitDto next;
        int streak;
        if (appts.Count > 0 && walkins.Count > 0)
        {
            if (apptStreak < 2) { next = appts[0]; appts.RemoveAt(0); streak = apptStreak + 1; }
            else { next = walkins[0]; walkins.RemoveAt(0); streak = 0; }
        }
        else if (appts.Count > 0)
        {
            next = appts[0]; appts.RemoveAt(0);
            streak = Math.Min(apptStreak + 1, 2);
        }
        else
        {
            next = walkins[0]; walkins.RemoveAt(0);
            streak = 0;
        }
        return (next, streak, false);
    }

    private static Dictionary<long, int> SimulateP1Positions(List<VisitDto> all, int streak, bool lastRet)
    {
        var returns = all.Where(v => v.Status == "WAIT_P1_RETURN").OrderBy(v => v.ReturnedAt).ThenBy(v => v.Id).ToList();
        var appts = all.Where(v => v.Status == "WAIT_P1" && v.VisitType == "APPT").OrderBy(v => v.QueueNumber).ToList();
        var walkins = all.Where(v => v.Status == "WAIT_P1" && v.VisitType == "WALKIN").OrderBy(v => v.QueueNumber).ToList();
        var map = new Dictionary<long, int>();
        int pos = 1;
        while (true)
        {
            var (pick, ns, nl) = PickNextP1(returns, appts, walkins, streak, lastRet);
            if (pick is null) break;
            map[pick.Id] = pos++;
            streak = ns; lastRet = nl;
        }
        return map;
    }

    private static (int Streak, bool LastRet) ReadState(SqliteConnection c)
    {
        int streak = Convert.ToInt32(Scalar(c, "SELECT Value FROM AppState WHERE Key='appt_streak'"));
        bool lastRet = Convert.ToInt32(Scalar(c, "SELECT Value FROM AppState WHERE Key='last_was_return'")) != 0;
        return (streak, lastRet);
    }

    private static List<VisitDto> ReadAllVisits(SqliteConnection c)
    {
        var list = new List<VisitDto>();
        using var cmd = Cmd(c, $"SELECT {VisitCols} FROM Visits v JOIN Patients p ON p.Id=v.PatientId ORDER BY v.QueueNumber ASC");
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) list.Add(ReadVisit(rd));
        return list;
    }

    private static VisitDto? ReadOneVisit(SqliteConnection c, long visitId)
    {
        using var cmd = Cmd(c, $"SELECT {VisitCols} FROM Visits v JOIN Patients p ON p.Id=v.PatientId WHERE v.Id=$id", ("$id", visitId));
        using var rd = cmd.ExecuteReader();
        return rd.Read() ? ReadVisit(rd) : null;
    }

    private static VisitDto ReadVisit(SqliteDataReader rd) => new(
        rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), rd.GetInt32(3),
        rd.GetString(4), rd.GetString(5), rd.GetInt32(6) != 0, rd.GetInt32(7) != 0,
        0, rd.GetString(8), rd.GetString(9), rd.GetString(10));

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonOpt) ?? throw new InvalidDataException("JSON lỗi");
    private static Msg Ok<T>(string action, T payload) => new(action, JsonSerializer.Serialize(payload), true, "");
    private static Msg Fail(string action, string err) => new(action, "{}", false, err);
    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");

    private static SqliteCommand Cmd(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    private static void Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, sql, args);
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, sql, args);
        return cmd.ExecuteScalar();
    }

    // Tự kiểm tra nhanh D1, D2, D3, D5, D7 trên DB tạm
    public static async Task SelfTestAsync()
    {
        static void Assert(bool ok, string msg) { if (!ok) throw new Exception("SELF-TEST FAIL: " + msg); }
        var tmp = Path.Combine(Path.GetTempPath(), "clinic_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // D1: xen kẽ 3 Hẹn, 3 Vãng lai -> H1, H2, V1, H3, V2, V3
            var d1 = new ClinicDb(Path.Combine(tmp, "d1.db"), Path.Combine(tmp, "u1"));
            var names = new[] { ("H1", "APPT"), ("V1", "WALKIN"), ("H2", "APPT"), ("V2", "WALKIN"), ("H3", "APPT"), ("V3", "WALKIN") };
            foreach (var (n, t) in names) await d1.RegisterAsync(new RegisterReq(Guid.NewGuid().ToString(), 0, n, "", t));
            var called = new List<string>();
            for (int i = 0; i < 6; i++) called.Add(Parse<VisitDto>((await d1.CallNextAsync(new CallNextReq("P1"))).Json).PatientName);
            Assert(string.Join(",", called) == "H1,H2,V1,H3,V2,V3", $"D1 sai thứ tự: {string.Join(",", called)}");

            // D3 + D7: chỉ định lần sau -> vào thẳng P3 -> quay lại P1 -> cấm chỉ định lần 2 -> từ chối phát thuốc khi chưa có toa
            var d3 = new ClinicDb(Path.Combine(tmp, "d3.db"), Path.Combine(tmp, "u3"));
            var rB = Parse<RegisterRes>((await d3.RegisterAsync(new RegisterReq("k1", 0, "B", "", "WALKIN"))).Json);
            Assert(!(await d3.DispenseAsync(new VisitIdReq(rB.VisitId))).Ok, "D7 phải từ chối khi chưa có toa");
            await d3.CallNextAsync(new CallNextReq("P1"));
            await d3.PrescribeAsync(new PrescribeReq(rB.VisitId, "Thuoc A", "P3", "2027-01-01"));
            Assert((await d3.CallNextAsync(new CallNextReq("P4"))).Json.Contains("READY_PHARMACY"), "D7 phải sang READY_PHARMACY");
            Assert((await d3.DispenseAsync(new VisitIdReq(rB.VisitId))).Ok, "D7 phát thuốc có toa phải OK");

            var rB2 = Parse<RegisterRes>((await d3.RegisterAsync(new RegisterReq("k2", rB.PatientId, "", "", "APPT"))).Json);
            Assert(rB2.Status == "WAIT_P3", $"D3 phải vào thẳng WAIT_P3, got {rB2.Status}");
            var up = await d3.UploadResultAsync(new UploadResultReq(rB2.VisitId, "P3", "ok", "a.jpg"), [1, 2, 3, 4]);
            Assert(up.Ok && Parse<UploadResultRes>(up.Json).Sha256 == Framing.Sha256Hex([1, 2, 3, 4]), "D6 hash lỗi");
            await d3.CallNextAsync(new CallNextReq("P1"));
            Assert(!(await d3.OrderTestAsync(new OrderTestReq(rB2.VisitId, "P3"))).Ok, "D3 phải từ chối nội soi lần 2");

            // D5: bấm trùng 3 lần + 20 request đồng thời
            var d5 = new ClinicDb(Path.Combine(tmp, "d5.db"), Path.Combine(tmp, "u5"));
            var x1 = Parse<RegisterRes>((await d5.RegisterAsync(new RegisterReq("dup", 0, "Dup", "", "WALKIN"))).Json);
            var x2 = Parse<RegisterRes>((await d5.RegisterAsync(new RegisterReq("dup", 0, "Dup", "", "WALKIN"))).Json);
            var x3 = Parse<RegisterRes>((await d5.RegisterAsync(new RegisterReq("dup", 0, "Dup", "", "WALKIN"))).Json);
            Assert(x1.QueueNumber == x2.QueueNumber && x2.QueueNumber == x3.QueueNumber && x2.Reused, "D5 idempotency lỗi");
            await Task.WhenAll(Enumerable.Range(0, 20).Select(i => d5.RegisterAsync(new RegisterReq($"b-{i}", 0, $"BN{i}", "", "WALKIN"))));
            var st = Parse<StateRes>((await d5.GetStateAsync()).Json);
            Assert(st.Visits.Count == 21 && st.Visits.Select(v => v.QueueNumber).Distinct().Count() == 21, "D5 concurrency lỗi");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
}