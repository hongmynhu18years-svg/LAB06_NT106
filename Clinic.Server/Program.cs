using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Clinic.Shared;

// Bước 1: dữ liệu tạm trong RAM. Bước 2 sẽ chuyển sang CSDL.
var patients = new List<PatientDto>();
var done = new Dictionary<Guid, string>();      // lệnh đã xử lý -> số phiếu
const int DelayMs = 0;                          // đặt 5000 khi demo D5
var clients = new ConcurrentDictionary<NetworkStream, SemaphoreSlim>();
var gate = new SemaphoreSlim(1);
char[] pattern = { 'R', 'H', 'V', 'H' };
int slot = 0, h = 0, v = 0;
long seq = 0;

// Nạp lại trạng thái từ CSDL
void Reload() => (patients, done, slot, h, v, seq) = Db.Load();
Db.Init();
Reload();
_ = FileService.RunAsync();   // cổng 5001 cho ảnh
Console.WriteLine($"Da nap {patients.Count} benh nhan tu CSDL");

var listener = new TcpListener(IPAddress.Any, 5000);
listener.Start();
Console.WriteLine("Server dang nghe cong 5000");
while (true) _ = HandleAsync(await listener.AcceptTcpClientAsync());

async Task HandleAsync(TcpClient tcp)
{
    using var _ = tcp;
    var stream = tcp.GetStream();
    clients[stream] = new SemaphoreSlim(1);
    try
    {
        while (true)
        {
            var m = await Frame.ReadAsync(stream);
            if (m.Type == "ping")
            {
                await SendAsync(stream, new Msg("pong", m.RequestId));
                continue;
            }
            await gate.WaitAsync();
            try
            {
                string? error = null;
                if (!done.ContainsKey(m.RequestId))
                {
                    error = Apply(m);
                    if (error == null && m.Type != "hello")
                    {
                        try
                        {
                            var ticket = m.Type == "register" ? patients[^1].Ticket : "";
                            Db.Save(patients, slot, h, v, seq, m.RequestId, ticket);
                            done[m.RequestId] = ticket;
                        }
                        catch (Exception ex)
                        {
                            error = "Lỗi CSDL: " + ex.Message;
                            Reload();   // bỏ thay đổi chưa lưu được
                        }
                    }
                }
                if (m.Type == "register") await Task.Delay(DelayMs);
                await SendAsync(stream, new Msg("result", m.RequestId, Error: error,
                    Ticket: done.GetValueOrDefault(m.RequestId)));
                var snap = new Msg("snapshot", Guid.Empty, Patients: patients.ToList());
                await Task.WhenAll(clients.Keys.Select(c => SendAsync(c, snap)));
            }
            finally { gate.Release(); }
        }
    }
    catch (Exception e) { Console.WriteLine("Client ngat: " + e.Message); }
    finally { clients.TryRemove(stream, out var _lock); }
}

async Task SendAsync(NetworkStream s, Msg m)
{
    if (!clients.TryGetValue(s, out var l)) return;
    await l.WaitAsync();
    try { await Frame.WriteAsync(s, m).WaitAsync(TimeSpan.FromSeconds(3)); }
    catch { clients.TryRemove(s, out var _lock); s.Close(); }
    finally { l.Release(); }
}

string? Apply(Msg m)
{
    switch (m.Type)
    {
        case "hello": return null;
        case "register": return Register(m);
        case "call": return m.Room == 1 ? CallRoom1() : CallRoom(m.Room);
        case "order": return Order(m.Room);
        case "prescribe":
            {
                int i = patients.FindIndex(p => p.Status == "Đang ở phòng 1");
                if (i < 0) return "Phòng 1 chưa có bệnh nhân";
                Move(i, "Chờ thuốc");
                return null;
            }
        case "finish": return FinishService(m.Room);
        case "ready": return Pharmacy(m.Ticket, "Chờ thuốc", "Mời lấy thuốc");
        case "dispense": return Pharmacy(m.Ticket, "Mời lấy thuốc", "Đã xong");
        default: return "Lệnh không hợp lệ";
    }
}

// Đổi trạng thái và cấp thứ tự mới trong hàng
void Move(int i, string status) => patients[i] = patients[i] with { Status = status, Seq = ++seq };

string? Register(Msg m)
{
    if (string.IsNullOrWhiteSpace(m.Name)) return "Chưa nhập tên";
    var g = m.HasAppointment ? "H" : "V";
    var ticket = g + (m.HasAppointment ? ++h : ++v).ToString("000");
    var status = m.OldAudio ? "Chờ phòng 2" : m.OldEndo ? "Chờ phòng 3" : "Chờ phòng 1";
    patients.Add(new(ticket, m.Name.Trim(), g, ++seq, status,
        m.OldAudio ? "Cần làm" : "", m.OldEndo ? "Cần làm" : ""));
    return null;
}

string? CallRoom1()
{
    if (patients.Any(p => p.Status == "Đang ở phòng 1")) return "Phòng 1 đang có bệnh nhân";
    for (int i = 0; i < 4; i++)
    {
        int s = (slot + i) % 4;
        var next = patients.Where(p => p.Status == "Chờ phòng 1" && p.Group[0] == pattern[s]).MinBy(p => p.Seq);
        if (next == null) continue;
        patients[patients.IndexOf(next)] = next with { Status = "Đang ở phòng 1" };
        slot = (s + 1) % 4;
        return null;
    }
    return "Không còn ai chờ";
}

string? CallRoom(int room)
{
    if (patients.Any(p => p.Status == $"Đang ở phòng {room}")) return $"Phòng {room} đang có bệnh nhân";
    var next = patients.Where(p => p.Status == $"Chờ phòng {room}").MinBy(p => p.Seq);
    if (next == null) return "Không còn ai chờ";
    patients[patients.IndexOf(next)] = next with { Status = $"Đang ở phòng {room}" };
    return null;
}

string? Order(int room)
{
    int i = patients.FindIndex(p => p.Status == "Đang ở phòng 1");
    if (i < 0) return "Phòng 1 chưa có bệnh nhân";
    var p = patients[i];
    if (room == 2)
    {
        if (p.ThinhLuc != "") return "Từ chối: lần khám này đã đo thính lực";
        patients[i] = p with { ThinhLuc = "Cần làm" };
    }
    else
    {
        if (p.NoiSoi != "") return "Từ chối: lần khám này đã nội soi";
        patients[i] = p with { NoiSoi = "Cần làm" };
    }
    Move(i, $"Chờ phòng {room}");
    return null;
}

string? FinishService(int room)
{
    int i = patients.FindIndex(p => p.Status == $"Đang ở phòng {room}");
    if (i < 0) return $"Phòng {room} chưa có bệnh nhân";
    var p = room == 2 ? patients[i] with { ThinhLuc = "Đã làm" } : patients[i] with { NoiSoi = "Đã làm" };
    patients[i] = p;
    if (p.ThinhLuc == "Cần làm") Move(i, "Chờ phòng 2");
    else if (p.NoiSoi == "Cần làm") Move(i, "Chờ phòng 3");
    else
    {
        patients[i] = p with { Group = "R" };   // quay lại phòng 1
        Move(i, "Chờ phòng 1");
    }
    return null;
}

string? Pharmacy(string? ticket, string from, string to)
{
    int i = patients.FindIndex(p => p.Ticket == ticket);
    if (i < 0) return "Hãy chọn một bệnh nhân trong bảng";
    if (patients[i].Status != from)
        return $"Từ chối: {ticket} đang \"{patients[i].Status}\", cần \"{from}\"";
    Move(i, to);
    return null;
}