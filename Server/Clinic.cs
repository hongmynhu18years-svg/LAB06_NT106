using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PhongKham;

// Toan bo nghiep vu. Trang thai nam HET trong SQLite, khong giu gi trong bo nho
// => tat cung may chu roi bat lai van dung nguyen hang cho.
class Clinic
{
    // LUAT XEP HANG (xem DAC_TA.md): vong 4 luot H, R, H, V cho moi phong kham.
    static readonly string[] Cycle = { "H", "R", "H", "V" };

    class Rule : Exception { public Rule(string m) : base(m) { } }

    readonly object _lock = new();     // xu ly tuan tu -> khong bao gio trung so
    readonly string _files, _cs;
    SqliteConnection _db = null!;
    SqliteTransaction? _tx;

    public Clinic(string dir)
    {
        _files = Path.Combine(dir, "files");
        Directory.CreateDirectory(_files);
        _cs = $"Data Source={Path.Combine(dir, "phongkham.db")}";
        InTransaction(() =>
        {
            Exec(@"
CREATE TABLE IF NOT EXISTS Patients(Id INTEGER PRIMARY KEY, Name TEXT, BirthYear INT, Phone TEXT);
CREATE TABLE IF NOT EXISTS Visits(Id INTEGER PRIMARY KEY, PatientId INT, Ticket TEXT, Day TEXT, Appt INT,
    Room TEXT, State TEXT, Returned INT DEFAULT 0, DidAudio INT DEFAULT 0, DidEndo INT DEFAULT 0,
    NeedAudio INT DEFAULT 0, NeedEndo INT DEFAULT 0, Seq INT, CreatedAt TEXT, UNIQUE(Day, Ticket));
CREATE TABLE IF NOT EXISTS Results(Id INTEGER PRIMARY KEY, VisitId INT, PatientId INT, Type TEXT, Text TEXT, At TEXT);
CREATE TABLE IF NOT EXISTS Files(Id INTEGER PRIMARY KEY, ResultId INT, Name TEXT, Path TEXT, Size INT, Sha256 TEXT);
CREATE TABLE IF NOT EXISTS Rx(Id INTEGER PRIMARY KEY, VisitId INT, PatientId INT, Text TEXT, NextAudio INT,
    NextEndo INT, FollowUp TEXT, At TEXT, DispensedAt TEXT);
CREATE TABLE IF NOT EXISTS Counters(Key TEXT PRIMARY KEY, Value INT);
CREATE TABLE IF NOT EXISTS Requests(Id TEXT PRIMARY KEY, Response TEXT);");
            if (Scalar("SELECT COUNT(*) FROM Patients") == 0) Seed();
        });
    }

    public (Response, byte[]?) Handle(Request r, byte[] data)
    {
        lock (_lock)
        {
            try
            {
                var res = new Response();
                byte[]? outData = null;
                InTransaction(() =>
                {
                    bool write = r.Op is not ("state" or "search" or "history" or "download");
                    if (write)
                    {
                        // Yeu cau da xu ly roi -> tra lai dung cau tra loi cu, khong lam lai
                        var old = Query("SELECT Response FROM Requests WHERE Id=$0", r.ReqId);
                        if (old.Count > 0)
                        {
                            res = JsonSerializer.Deserialize<Response>((string)old[0]["Response"])!;
                            return;
                        }
                    }
                    switch (r.Op)
                    {
                        case "state": res.Visits = State(); break;
                        case "search": res.Patients = Search(r.Text); break;
                        case "history": History(r.PatientId, res); break;
                        case "download": outData = Download(r.FileId); break;
                        case "register": res.Message = Register(r); break;
                        case "savepatient": SavePatient(r); res.Message = $"Đã lưu hồ sơ {r.Name.Trim()}"; break;
                        case "saverx": res.Message = SaveRx(r); break;
                        case "call": res.Message = Call(r.Room); break;
                        case "note": res.Message = Note(r); break;
                        case "order": res.Message = Order(r); break;
                        case "prescribe": res.Message = Prescribe(r); break;
                        case "upload": res.Message = Upload(r, data); break;
                        case "finish": res.Message = Finish(r); break;
                        case "ready": res.Message = Ready(r.VisitId); break;
                        case "dispense": res.Message = Dispense(r.VisitId); break;
                        default: throw new Rule("Lệnh không hợp lệ");
                    }
                    // Ghi cung giao dich voi thay doi du lieu: hoac ca hai, hoac khong gi ca
                    if (write) Exec("INSERT INTO Requests VALUES($0,$1)", r.ReqId, JsonSerializer.Serialize(res));
                });
                return (res, outData);
            }
            catch (Rule e) { return (new Response { Ok = false, Message = e.Message }, null); }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return (new Response { Ok = false, Message = "Lỗi máy chủ: " + e.Message }, null);
            }
        }
    }

    // ---------------- Tiep nhan ----------------
    // PatientId = 0: ho so moi (trung ten + nam sinh + SDT thi dung lai). Khac 0: cap nhat ho so cu.
    int SavePatient(Request r)
    {
        var name = r.Name.Trim();
        var phone = r.Phone.Trim();
        int pid = r.PatientId;
        if (name == "" || r.BirthYear < 1900 || r.BirthYear > DateTime.Now.Year)
            throw new Rule("Cần nhập họ tên và năm sinh hợp lệ");
        if (pid == 0)
        {
            var found = Query("SELECT Id FROM Patients WHERE Name=$0 AND BirthYear=$1 AND Phone=$2", name, r.BirthYear, phone);
            if (found.Count > 0) return Int(found[0]["Id"]);
            Exec("INSERT INTO Patients(Name,BirthYear,Phone) VALUES($0,$1,$2)", name, r.BirthYear, phone);
            return (int)Scalar("SELECT last_insert_rowid()");
        }
        if (Scalar("SELECT COUNT(*) FROM Patients WHERE Id=$0", pid) == 0) throw new Rule("Không tìm thấy hồ sơ");
        Exec("UPDATE Patients SET Name=$0,BirthYear=$1,Phone=$2 WHERE Id=$3", name, r.BirthYear, phone, pid);
        return pid;
    }

    string Register(Request r)
    {
        int pid = SavePatient(r);
        var name = r.Name.Trim();

        var active = Query("SELECT Ticket FROM Visits WHERE PatientId=$0 AND Room<>'DONE'", pid);
        if (active.Count > 0) return $"Số của {name}: {active[0]["Ticket"]} (đã đăng ký trước đó)";

        // Co hen chi duoc tinh khi den trong khoang +-30 phut so voi gio hen
        bool appt = TimeSpan.TryParse(r.AppointmentTime, out var t)
                    && Math.Abs((DateTime.Now.TimeOfDay - t).TotalMinutes) <= 30;
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        var prefix = appt ? "H" : "V";
        var ticket = $"{prefix}{Next(prefix + day):000}";

        // Chi dinh con treo tu toa thuoc gan nhat?
        bool needAudio = false, needEndo = false;
        var rx = Query("SELECT VisitId,NextAudio,NextEndo FROM Rx WHERE PatientId=$0 ORDER BY Id DESC LIMIT 1", pid);
        if (rx.Count > 0)
        {
            bool Done(string type) => Scalar("SELECT COUNT(*) FROM Results WHERE PatientId=$0 AND Type=$1 AND VisitId>$2",
                pid, type, rx[0]["VisitId"]) > 0;
            needAudio = Int(rx[0]["NextAudio"]) == 1 && !Done("THINHLUC");
            needEndo = Int(rx[0]["NextEndo"]) == 1 && !Done("NOISOI");
        }
        var room = needAudio ? "P2" : needEndo ? "P3" : "P1";
        Exec(@"INSERT INTO Visits(PatientId,Ticket,Day,Appt,Room,State,NeedAudio,NeedEndo,Seq,CreatedAt)
               VALUES($0,$1,$2,$3,$4,'CHO',$5,$6,$7,$8)",
             pid, ticket, day, appt, room, needAudio, needEndo, Next("seq"), Now());
        var late = r.AppointmentTime != "" && !appt ? " (ngoài khung giờ hẹn nên xếp như vãng lai)" : "";
        return $"Số của {name}: {ticket} → {RoomName(room)}{late}";
    }

    // ---------------- Hang cho ----------------
    static string Group(Dictionary<string, object> v) => Int(v["Returned"]) == 1 ? "R" : Int(v["Appt"]) == 1 ? "H" : "V";

    // Tra ve hang cho cua mot phong THEO DUNG THU TU SE GOI, kem vi tri vong sau moi luot goi.
    List<(Dictionary<string, object> visit, int turnAfter)> QueueOf(string room)
    {
        var waiting = Query("SELECT * FROM Visits WHERE Room=$0 AND State='CHO' ORDER BY Seq", room);
        var order = new List<(Dictionary<string, object>, int)>();
        if (room == "THUOC") { order.AddRange(waiting.Select(v => (v, 0))); return order; }
        var groups = Cycle.Distinct().ToDictionary(g => g, g => new Queue<Dictionary<string, object>>(waiting.Where(v => Group(v) == g)));
        int turn = (int)Scalar("SELECT COALESCE((SELECT Value FROM Counters WHERE Key=$0),0)", "turn" + room);
        while (order.Count < waiting.Count)
        {
            var q = groups[Cycle[turn]];
            turn = (turn + 1) % Cycle.Length;          // nhom rong thi bo qua luot do
            if (q.Count > 0) order.Add((q.Dequeue(), turn));
        }
        return order;
    }

    string Call(string room)
    {
        if (room is not ("P1" or "P2" or "P3")) throw new Rule("Phòng không hợp lệ");
        var busy = Query("SELECT Ticket FROM Visits WHERE Room=$0 AND State='DANG'", room);
        if (busy.Count > 0) throw new Rule($"Đang khám số {busy[0]["Ticket"]}, hãy hoàn tất trước khi gọi số mới");
        var queue = QueueOf(room);
        if (queue.Count == 0) throw new Rule("Không có ai đang chờ");
        var (v, turn) = queue[0];
        Exec("UPDATE Visits SET State='DANG' WHERE Id=$0", v["Id"]);
        Exec("INSERT OR REPLACE INTO Counters VALUES($0,$1)", "turn" + room, turn);
        return $"Mời số {v["Ticket"]} vào {RoomName(room)}";
    }

    void MoveTo(int visitId, string room) =>
        Exec("UPDATE Visits SET Room=$0, State='CHO', Returned=1, Seq=$1 WHERE Id=$2", room, Next("seq"), visitId);

    // Bac si chi thao tac duoc voi benh nhan DANG kham o phong minh
    Dictionary<string, object> Examining(int visitId, string room)
    {
        var v = Query("SELECT * FROM Visits WHERE Id=$0", visitId);
        if (v.Count == 0 || (string)v[0]["Room"] != room || (string)v[0]["State"] != "DANG")
            throw new Rule($"Bệnh nhân này không đang khám ở {RoomName(room)}");
        return v[0];
    }

    // ---------------- Phong 1 ----------------
    string Note(Request r)
    {
        var v = Examining(r.VisitId, "P1");
        if (r.Text.Trim() == "") throw new Rule("Chưa nhập kết quả khám");
        Exec("INSERT INTO Results(VisitId,PatientId,Type,Text,At) VALUES($0,$1,'KHAM',$2,$3)",
             r.VisitId, v["PatientId"], r.Text.Trim(), Now());
        return "Đã lưu kết quả khám";
    }

    string Order(Request r)
    {
        var v = Examining(r.VisitId, "P1");
        bool audio = r.Room == "P2";
        if (!audio && r.Room != "P3") throw new Rule("Chỉ định không hợp lệ");
        if (Int(v[audio ? "DidAudio" : "DidEndo"]) == 1)
            throw new Rule($"Từ chối: bệnh nhân {v["Ticket"]} đã {(audio ? "đo thính lực" : "nội soi")} trong lần khám này");
        Exec($"UPDATE Visits SET {(audio ? "NeedAudio" : "NeedEndo")}=1 WHERE Id=$0", r.VisitId);
        MoveTo(r.VisitId, r.Room);
        return $"{v["Ticket"]} → {RoomName(r.Room)}";
    }

    // Them / sua toa cua luot kham nay, benh nhan VAN o phong 1
    string SaveRx(Request r)
    {
        var v = Examining(r.VisitId, "P1");
        if (r.Text.Trim() == "") throw new Rule("Toa thuốc đang trống");
        if (Scalar("SELECT COUNT(*) FROM Rx WHERE VisitId=$0", r.VisitId) == 0)
            Exec("INSERT INTO Rx(VisitId,PatientId,Text,NextAudio,NextEndo,FollowUp,At) VALUES($0,$1,$2,$3,$4,$5,$6)",
                 r.VisitId, v["PatientId"], r.Text.Trim(), r.NextAudio, r.NextEndo, r.FollowUp, Now());
        else
            Exec("UPDATE Rx SET Text=$0,NextAudio=$1,NextEndo=$2,FollowUp=$3,At=$4 WHERE VisitId=$5",
                 r.Text.Trim(), r.NextAudio, r.NextEndo, r.FollowUp, Now(), r.VisitId);
        return $"Đã lưu toa thuốc cho {v["Ticket"]}";
    }

    // Da kham xong o phong 1 -> sang quay thuoc (bat buoc da co toa)
    string Prescribe(Request r)
    {
        var v = Examining(r.VisitId, "P1");
        if (r.Text.Trim() != "") SaveRx(r);
        else if (Scalar("SELECT COUNT(*) FROM Rx WHERE VisitId=$0", r.VisitId) == 0)
            throw new Rule("Chưa có toa thuốc, không thể kết thúc khám");
        MoveTo(r.VisitId, "THUOC");
        return $"{v["Ticket"]} đã khám xong → quầy thuốc";
    }

    // ---------------- Phong 2, 3 ----------------
    int ResultOfThisVisit(Dictionary<string, object> v, string room, string text)
    {
        var type = room == "P2" ? "THINHLUC" : "NOISOI";
        var found = Query("SELECT Id FROM Results WHERE VisitId=$0 AND Type=$1", v["Id"], type);
        if (found.Count == 0)
        {
            Exec("INSERT INTO Results(VisitId,PatientId,Type,Text,At) VALUES($0,$1,$2,$3,$4)",
                 v["Id"], v["PatientId"], type, text.Trim(), Now());
            return (int)Scalar("SELECT last_insert_rowid()");
        }
        int id = Int(found[0]["Id"]);
        if (text.Trim() != "") Exec("UPDATE Results SET Text=trim(Text || char(10) || $0, char(10)) WHERE Id=$1 AND instr(Text,$0)=0", text.Trim(), id);
        return id;
    }

    string Upload(Request r, byte[] data)
    {
        if (r.Room is not ("P2" or "P3")) throw new Rule("Chỉ phòng 2, 3 tải kết quả");
        var v = Examining(r.VisitId, r.Room);
        if (data.Length == 0) throw new Rule("Tệp rỗng");
        var name = Path.GetFileName(r.Name.Replace('\\', '/'));
        SaveFile(ResultOfThisVisit(v, r.Room, r.Text), name, data);
        return $"Đã lưu {name} ({data.Length:N0} byte) SHA256={Hash(data)}";
    }

    void SaveFile(int resultId, string name, byte[] data)
    {
        var path = Guid.NewGuid().ToString("N") + Path.GetExtension(name);
        using (var f = File.Create(Path.Combine(_files, path))) { f.Write(data); f.Flush(true); }
        Exec("INSERT INTO Files(ResultId,Name,Path,Size,Sha256) VALUES($0,$1,$2,$3,$4)",
             resultId, name, path, data.Length, Hash(data));
    }

    static string Hash(byte[] d) => Convert.ToHexString(SHA256.HashData(d));

    string Finish(Request r)
    {
        if (r.Room is not ("P2" or "P3")) throw new Rule("Phòng không hợp lệ");
        var v = Examining(r.VisitId, r.Room);
        bool audio = r.Room == "P2";
        ResultOfThisVisit(v, r.Room, r.Text);
        Exec($"UPDATE Visits SET {(audio ? "DidAudio=1, NeedAudio=0" : "DidEndo=1, NeedEndo=0")} WHERE Id=$0", r.VisitId);
        var next = audio && Int(v["NeedEndo"]) == 1 ? "P3" : "P1";
        MoveTo(r.VisitId, next);
        return $"{v["Ticket"]} xong → {RoomName(next)}";
    }

    // ---------------- Quay thuoc ----------------
    Dictionary<string, object> Visit(int id)
    {
        var v = Query("SELECT * FROM Visits WHERE Id=$0", id);
        return v.Count > 0 ? v[0] : throw new Rule("Chưa chọn bệnh nhân");
    }

    string Ready(int id)
    {
        var v = Visit(id);
        if ((string)v["Room"] != "THUOC") throw new Rule($"Từ chối: {v["Ticket"]} chưa có toa thuốc ({Status(v)})");
        Exec("UPDATE Visits SET State='MOI' WHERE Id=$0", id);
        return $"Mời số {v["Ticket"]} đến lấy thuốc";
    }

    string Dispense(int id)
    {
        var v = Visit(id);
        if ((string)v["Room"] != "THUOC")
            throw new Rule((string)v["Room"] == "DONE" ? $"Từ chối: {v["Ticket"]} đã nhận thuốc và ra về"
                                                       : $"Từ chối: {v["Ticket"]} chưa có toa thuốc ({Status(v)})");
        if ((string)v["State"] != "MOI") throw new Rule($"Hãy gọi số {v["Ticket"]} đến lấy thuốc trước");
        Exec("UPDATE Rx SET DispensedAt=$0 WHERE VisitId=$1", Now(), id);
        Exec("UPDATE Visits SET Room='DONE', State='' WHERE Id=$0", id);
        return $"Đã phát thuốc cho {v["Ticket"]}";
    }

    // ---------------- Doc du lieu ----------------
    static string RoomName(string room) => room switch
    { "P1" => "phòng 1 (khám)", "P2" => "phòng 2 (thính lực)", "P3" => "phòng 3 (nội soi)", "THUOC" => "quầy thuốc", _ => "đã về" };

    static string Status(Dictionary<string, object> v) => ((string)v["Room"], (string)v["State"]) switch
    {
        ("DONE", _) => "Đã nhận thuốc, ra về",
        ("THUOC", "MOI") => "Mời đến lấy thuốc",
        (var r, "DANG") => "Đang khám ở " + RoomName(r),
        ("P1", _) when Int(v["Returned"]) == 1 => "Chờ phòng 1 (quay lại)",
        (var r, _) => "Chờ " + RoomName(r)
    };

    List<VisitDto> State()
    {
        var pos = new Dictionary<int, int>();
        foreach (var room in new[] { "P1", "P2", "P3", "THUOC" })
        {
            var q = QueueOf(room);
            for (int i = 0; i < q.Count; i++) pos[Int(q[i].visit["Id"])] = i + 1;
        }
        return Query(@"SELECT v.*, p.Name FROM Visits v JOIN Patients p ON p.Id=v.PatientId
                       WHERE v.Room<>'DONE' OR v.Day=$0 ORDER BY v.Id", DateTime.Now.ToString("yyyy-MM-dd"))
            .Select(v => new VisitDto
            {
                Id = Int(v["Id"]), PatientId = Int(v["PatientId"]), Ticket = (string)v["Ticket"], Name = (string)v["Name"],
                Room = (string)v["Room"], State = (string)v["State"], Status = Status(v),
                Position = pos.GetValueOrDefault(Int(v["Id"])),
                Exam = (string)v["Room"] is "THUOC" or "DONE" ? "Đã xong" : (string)v["Room"] == "P1" && (string)v["State"] == "DANG" ? "Đang khám" : "",
                Audio = Int(v["DidAudio"]) == 1 ? "Đã đo" : Int(v["NeedAudio"]) == 1 ? "Chưa đo" : "",
                Endo = Int(v["DidEndo"]) == 1 ? "Đã nội soi" : Int(v["NeedEndo"]) == 1 ? "Chưa nội soi" : ""
            }).ToList();
    }

    List<PatientDto> Search(string text) =>
        Query("SELECT * FROM Patients WHERE Name LIKE $0 OR Phone LIKE $0 ORDER BY Id DESC LIMIT 50", $"%{text.Trim()}%")
            .Select(p => new PatientDto { Id = Int(p["Id"]), Name = (string)p["Name"], BirthYear = Int(p["BirthYear"]), Phone = (string)p["Phone"] })
            .ToList();

    void History(int patientId, Response res)
    {
        var s = new StringBuilder();
        var names = new Dictionary<string, string> { ["KHAM"] = "KHÁM", ["THINHLUC"] = "THÍNH LỰC", ["NOISOI"] = "NỘI SOI" };
        foreach (var x in Query("SELECT * FROM Results WHERE PatientId=$0 ORDER BY Id DESC", patientId))
        {
            var title = $"{x["At"]}  {names[(string)x["Type"]]}";
            s.AppendLine(title).AppendLine("   " + ((string)x["Text"]).Replace("\n", "\n   "));
            foreach (var f in Query("SELECT * FROM Files WHERE ResultId=$0", x["Id"]))
                res.Files.Add(new FileDto { Id = Int(f["Id"]), Title = title, Name = (string)f["Name"],
                    Size = (long)f["Size"], Sha256 = (string)f["Sha256"] });
        }
        s.AppendLine().AppendLine("===== TOA THUỐC =====");
        foreach (var x in Query("SELECT * FROM Rx WHERE PatientId=$0 ORDER BY Id DESC", patientId))
        {
            var next = (Int(x["NextAudio"]) == 1 ? " [lần sau: đo thính lực]" : "") + (Int(x["NextEndo"]) == 1 ? " [lần sau: nội soi]" : "");
            s.AppendLine($"{x["At"]}{next}  Tái khám: {x["FollowUp"]}").AppendLine("   " + ((string)x["Text"]).Replace("\n", "\n   "));
        }
        res.History = s.ToString().ReplaceLineEndings("\r\n");
    }

    byte[] Download(int fileId)
    {
        var f = Query("SELECT Path FROM Files WHERE Id=$0", fileId);
        if (f.Count == 0) throw new Rule("Không có tệp");
        return File.ReadAllBytes(Path.Combine(_files, (string)f[0]["Path"]));
    }

    // ---------------- Lenh tren may chu ----------------
    public string Count()
    {
        lock (_lock)
        {
            string s = "";
            InTransaction(() => s = $"Tổng lượt khám trong CSDL: {Scalar("SELECT COUNT(*) FROM Visits")} | " +
                $"Số bị trùng: {Scalar("SELECT COUNT(*) FROM (SELECT 1 FROM Visits GROUP BY Day,Ticket HAVING COUNT(*)>1)")}");
            return s;
        }
    }

    public string Summary()
    {
        lock (_lock)
        {
            var s = new StringBuilder();
            InTransaction(() =>
            {
                var day = DateTime.Now.ToString("yyyy-MM-dd");
                foreach (var x in Query("SELECT Room,State,COUNT(*) AS N FROM Visits WHERE Day=$0 GROUP BY Room,State", day))
                    s.AppendLine($"{x["Room"],-6} {x["State"],-5} {x["N"]}");
                s.AppendLine($"Tổng đăng ký hôm nay: {Scalar("SELECT COUNT(*) FROM Visits WHERE Day=$0", day)}");
                s.AppendLine($"Trạng thái không hợp lệ: {Scalar(@"SELECT COUNT(*) FROM Visits WHERE NOT (
                    (Room IN('P1','P2','P3') AND State IN('CHO','DANG')) OR (Room='THUOC' AND State IN('CHO','MOI')) OR (Room='DONE' AND State=''))")}");
            });
            return s.ToString();
        }
    }

    // Du lieu mau de demo D3, D6
    void Seed()
    {
        var at = DateTime.Now.AddDays(-30);
        void Old(string name, int year, string phone, bool nextEndo)
        {
            Exec("INSERT INTO Patients(Name,BirthYear,Phone) VALUES($0,$1,$2)", name, year, phone);
            var pid = Scalar("SELECT last_insert_rowid()");
            Exec("INSERT INTO Visits(PatientId,Ticket,Day,Appt,Room,State,Seq,CreatedAt) VALUES($0,$1,$2,0,'DONE','',0,$3)",
                 pid, "CU" + pid, at.ToString("yyyy-MM-dd"), at.ToString("yyyy-MM-dd HH:mm"));
            var vid = Scalar("SELECT last_insert_rowid()");
            foreach (var (type, text) in new[] { ("NOISOI", "Niêm mạc mũi phù nề nhẹ"), ("THINHLUC", "Nghe kém nhẹ tai trái") })
            {
                Exec("INSERT INTO Results(VisitId,PatientId,Type,Text,At) VALUES($0,$1,$2,$3,$4)", vid, pid, type, text, at.ToString("yyyy-MM-dd HH:mm"));
                SaveFile((int)Scalar("SELECT last_insert_rowid()"), type.ToLower() + "_mau.bmp", SampleBmp(type == "NOISOI"));
            }
            Exec("INSERT INTO Rx(VisitId,PatientId,Text,NextAudio,NextEndo,FollowUp,At,DispensedAt) VALUES($0,$1,$2,0,$3,$4,$5,$5)",
                 vid, pid, "Xịt mũi ngày 2 lần, 7 ngày", nextEndo, DateTime.Now.ToString("yyyy-MM-dd"), at.ToString("yyyy-MM-dd HH:mm"));
        }
        Old("Trần Thị Bình", 1990, "0900000001", true);    // benh nhan B: con chi dinh noi soi
        Old("Lê Văn Cường", 1985, "0900000002", false);    // benh nhan C: khong co chi dinh treo
    }

    static byte[] SampleBmp(bool red)
    {
        const int w = 200, h = 150;
        var ms = new MemoryStream();
        var b = new BinaryWriter(ms);
        b.Write((ushort)0x4D42); b.Write(54 + w * h * 3); b.Write(0); b.Write(54);
        b.Write(40); b.Write(w); b.Write(h); b.Write((ushort)1); b.Write((ushort)24);
        b.Write(new byte[24]);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { b.Write((byte)(red ? 80 : 200)); b.Write((byte)y); b.Write((byte)(red ? 220 : x)); }
        return ms.ToArray();
    }

    // ---------------- Truy cap SQLite ----------------
    void InTransaction(Action work)
    {
        using var db = new SqliteConnection(_cs);
        db.Open();
        using var tx = db.BeginTransaction();
        _db = db; _tx = tx;
        work();
        tx.Commit();       // loi giua chung -> tu rollback
    }

    SqliteCommand Command(string sql, object[] a)
    {
        var c = _db.CreateCommand();
        c.Transaction = _tx;
        c.CommandText = sql;
        for (int i = 0; i < a.Length; i++) c.Parameters.AddWithValue("$" + i, a[i]);
        return c;
    }

    void Exec(string sql, params object[] a) { using var c = Command(sql, a); c.ExecuteNonQuery(); }
    long Scalar(string sql, params object[] a) { using var c = Command(sql, a); return Convert.ToInt64(c.ExecuteScalar()); }

    List<Dictionary<string, object>> Query(string sql, params object[] a)
    {
        using var c = Command(sql, a);
        using var rd = c.ExecuteReader();
        var rows = new List<Dictionary<string, object>>();
        while (rd.Read())
            rows.Add(Enumerable.Range(0, rd.FieldCount).ToDictionary(rd.GetName, rd.GetValue));
        return rows;
    }

    static int Int(object o) => Convert.ToInt32(o);
    static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    int Next(string key)
    {
        Exec("INSERT INTO Counters VALUES($0,1) ON CONFLICT(Key) DO UPDATE SET Value=Value+1", key);
        return (int)Scalar("SELECT Value FROM Counters WHERE Key=$0", key);
    }
}
