using System.Security.Cryptography;
using System.Text.Json;
using ClinicServer.Repositories;
using ClinicServer.Server;
using ClinicServer.Services;

var manager = new ClientManager();
var store = new QueueStore();

string? connStr = Environment.GetEnvironmentVariable("CLINIC_SQL_CONN");
ClinicDbRepository? dbRepo = string.IsNullOrWhiteSpace(connStr) ? null : new ClinicDbRepository(connStr);
bool dbOnline = dbRepo is not null && await dbRepo.CanConnectAsync(CancellationToken.None);
Console.WriteLine(dbOnline ? "SQL Server persistence: ENABLED" : "SQL Server persistence: IN-MEMORY FALLBACK (set CLINIC_SQL_CONN to enable)");

string uploadDir = Path.Combine(AppContext.BaseDirectory, "UploadedOrders");
Directory.CreateDirectory(uploadDir);

var dispatcher = new MessageDispatcher(async (command, payload, ct) =>
{
    using var doc = JsonDocument.Parse(payload);
    var root = doc.RootElement;

    switch (command)
    {
        case "REGISTER":
        {
            string key = root.TryGetProperty("idempotencyKey", out var k) ? k.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
            string name = root.TryGetProperty("patientName", out var n) ? n.GetString() ?? "Bệnh nhân lẻ" : "Bệnh nhân lẻ";
            int room = root.TryGetProperty("roomNumber", out var r) ? r.GetInt32() : 1;
            string type = root.TryGetProperty("visitType", out var t) ? t.GetString() ?? "WALKIN" : "WALKIN";
            int weight = QueuePolicy.GetBaseWeight(type);

            int? dbVisitId = null;
            if (dbOnline && dbRepo is not null)
            {
                try
                {
                    var dbRes = await dbRepo.RegisterAsync(key, name, room, type, weight, ct);
                    dbVisitId = dbRes.VisitId;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DB WARN] {ex.Message}");
                }
            }

            var (ticket, isDup) = store.Register(key, name, room, type, dbVisitId);

            var evt = new TcpFrame(FrameType.Event, JsonSerializer.Serialize(new
            {
                @event = "QUEUE_UPDATED",
                ticket,
                isDuplicate = isDup,
                snapshot = store.GetSnapshot()
            }));
            _ = manager.BroadcastAsync(evt, ct);

            return JsonSerializer.Serialize(new { ok = true, command, isDuplicate = isDup, dbPersisted = dbVisitId.HasValue, ticket });
        }
        case "CALL_NEXT":
        {
            int room = root.TryGetProperty("roomNumber", out var r) ? r.GetInt32() : 1;
            var called = store.CallNext(room);

            var evt = new TcpFrame(FrameType.Event, JsonSerializer.Serialize(new
            {
                @event = "TICKET_CALLED",
                roomNumber = room,
                ticket = called,
                snapshot = store.GetSnapshot()
            }));
            _ = manager.BroadcastAsync(evt, ct);

            return JsonSerializer.Serialize(new { ok = true, command, ticket = called });
        }
        case "ROUTE_PATIENT":
        {
            int currentRoom = root.TryGetProperty("currentRoom", out var r) ? r.GetInt32() : 1;
            bool audio = root.TryGetProperty("needsAudio", out var a) && a.GetBoolean();
            bool endo = root.TryGetProperty("needsEndoscopy", out var e) && e.GetBoolean();
            int nextRoom = store.RoutePatient(currentRoom, audio, endo);
            return JsonSerializer.Serialize(new { ok = true, command, currentRoom, nextRoom });
        }
        case "UPLOAD_IMAGE":
        {
            int visitId = root.TryGetProperty("visitId", out var v) ? v.GetInt32() : 101;
            string orderCode = root.TryGetProperty("orderCode", out var o) ? o.GetString() ?? "ORDER" : "ORDER";
            string fileName = Path.GetFileName(root.TryGetProperty("fileName", out var f) ? f.GetString() ?? "scan.png" : "scan.png");
            string expectedHash = root.TryGetProperty("sha256", out var h) ? h.GetString() ?? "" : "";
            string base64 = root.TryGetProperty("base64Data", out var b) ? b.GetString() ?? "" : "";

            byte[] bytes = Convert.FromBase64String(base64);
            string actualHash = Convert.ToHexString(SHA256.HashData(bytes));
            bool verified = string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase);

            string safeName = $"{visitId}_{DateTime.UtcNow:yyyyMMddHHmmss}_{fileName}";
            string savePath = Path.Combine(uploadDir, safeName);
            await File.WriteAllBytesAsync(savePath, bytes, ct);

            var rec = store.RecordOrder(visitId, orderCode, savePath, actualHash, bytes.Length, verified);
            if (dbOnline && dbRepo is not null)
            {
                try { await dbRepo.SaveOrderAsync(visitId, orderCode, savePath, actualHash, "Uploaded via TCP", ct); }
                catch { }
            }

            return JsonSerializer.Serialize(new { ok = true, command, verified, actualHash, bytes = bytes.Length, savedPath = savePath, record = rec });
        }
        case "COMPLETE_VISIT":
        {
            int visitId = root.TryGetProperty("visitId", out var v) ? v.GetInt32() : 101;
            int room = root.TryGetProperty("roomNumber", out var r) ? r.GetInt32() : 1;
            string notes = root.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "";
            string orderCode = root.TryGetProperty("orderCode", out var o) ? o.GetString() ?? "" : "";
            string sha256 = root.TryGetProperty("sha256", out var h) ? h.GetString() ?? "" : "";

            var res = store.CompleteVisit(visitId, room, notes, orderCode, sha256);
            var evt = new TcpFrame(FrameType.Event, JsonSerializer.Serialize(new
            {
                @event = "VISIT_COMPLETED",
                visitId,
                roomNumber = room,
                snapshot = store.GetSnapshot()
            }));
            _ = manager.BroadcastAsync(evt, ct);

            return JsonSerializer.Serialize(new { ok = true, command, visitId, room, res.DuplicateOrder, res.CompletedCount });
        }
        case "GET_HISTORY":
        {
            int? vid = root.TryGetProperty("visitId", out var v) && v.TryGetInt32(out var id) && id > 0 ? id : null;
            return JsonSerializer.Serialize(new { ok = true, command, history = store.GetHistory(vid) });
        }
        case "GET_PRESCRIPTIONS":
        {
            return JsonSerializer.Serialize(new { ok = true, command, prescriptions = store.GetPrescriptions() });
        }
        case "DISPENSE_PRESCRIPTION":
        {
            int visitId = root.TryGetProperty("visitId", out var v) ? v.GetInt32() : 101;
            bool ok = store.DispensePrescription(visitId);
            return JsonSerializer.Serialize(new { ok, command, visitId });
        }
        case "DAILY_SUMMARY_D7":
        {
            return JsonSerializer.Serialize(new { ok = true, command, summary = store.GetDailySummaryD7() });
        }
        default:
            return JsonSerializer.Serialize(new { ok = true, command, receivedAt = DateTime.UtcNow });
    }
});

var server = new TcpServer(9000, manager, dispatcher);
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

Console.WriteLine("ClinicServer listening on port 9000 (FULL D1-D7 + TCP Upload + SQL fallback)...");
await server.StartAsync(cts.Token);
