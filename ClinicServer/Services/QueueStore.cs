namespace ClinicServer.Services;

public sealed record LiveTicket(
    int VisitId,
    int RoomNumber,
    int TicketNumber,
    string PatientName,
    string QueueType,
    int BaseWeight,
    int AgingScore,
    string Status,
    DateTime CreatedAt,
    string? Notes = null
);

public sealed record StoredOrder(
    int VisitId,
    string OrderCode,
    string SavedPath,
    string Sha256,
    long Bytes,
    bool Verified,
    DateTime CreatedAt
);

public sealed record PrescriptionItem(
    int VisitId,
    string Ticket,
    string PatientName,
    string Medication,
    string Dosage,
    string Status
);

public sealed class QueueStore
{
    private readonly object _lock = new();
    private int _visitSeq = 100;
    private readonly Dictionary<int, int> _counters = new() { [1] = 0, [2] = 0, [3] = 0, [4] = 0 };
    private readonly Dictionary<string, LiveTicket> _byKey = new();
    private readonly List<LiveTicket> _items = new();
    private readonly Dictionary<int, LiveTicket?> _serving = new() { [1] = null, [2] = null, [3] = null, [4] = null };
    private readonly Dictionary<int, int> _completedByRoom = new() { [1] = 0, [2] = 0, [3] = 0, [4] = 0 };
    private readonly List<StoredOrder> _orders = new();
    private readonly List<PrescriptionItem> _prescriptions = new();
    private readonly QueueScheduler _scheduler = new();
    private readonly PatientFlowService _flow = new();
    private readonly FollowUpService _followUp = new();

    public QueueStore()
    {
        _prescriptions.Add(new PrescriptionItem(101, "P4-1", "Nguyễn Văn A", "Amoxicillin 500mg", "1 viên x 3/ngày", "WAITING"));
    }

    public (LiveTicket Ticket, bool IsDuplicate) Register(
        string idempotencyKey, string patientName, int roomNumber, string queueType, int? explicitVisitId = null)
    {
        lock (_lock)
        {
            if (_byKey.TryGetValue(idempotencyKey, out var existing))
                return (existing, true);

            if (!_counters.ContainsKey(roomNumber))
                _counters[roomNumber] = 0;

            int ticketNum = ++_counters[roomNumber];
            int visitId = explicitVisitId ?? ++_visitSeq;
            int weight = QueuePolicy.GetBaseWeight(queueType);
            var ticket = new LiveTicket(
                visitId,
                roomNumber,
                ticketNum,
                string.IsNullOrWhiteSpace(patientName) ? "Bệnh nhân lẻ" : patientName.Trim(),
                queueType,
                weight,
                0,
                "WAITING",
                DateTime.UtcNow
            );

            _items.Add(ticket);
            _byKey[idempotencyKey] = ticket;
            return (ticket, false);
        }
    }

    public LiveTicket? CallNext(int roomNumber)
    {
        lock (_lock)
        {
            var waiting = _items
                .Where(x => x.RoomNumber == roomNumber && x.Status == "WAITING")
                .Select(x => new QueueEntry(0, x.VisitId, x.RoomNumber, x.TicketNumber, x.QueueType, x.BaseWeight, x.AgingScore, x.CreatedAt))
                .ToList();

            var chosen = _scheduler.SelectNext(waiting, DateTime.UtcNow);
            if (chosen is null) return null;

            int idx = _items.FindIndex(x => x.RoomNumber == roomNumber && x.TicketNumber == chosen.TicketNumber);
            if (idx < 0) return null;

            var updated = _items[idx] with { Status = "CALLED" };
            _items[idx] = updated;
            _serving[roomNumber] = updated;
            return updated;
        }
    }

    public int RoutePatient(int currentRoom, bool needsAudio, bool needsEndoscopy)
        => _flow.ResolveNextRoom(currentRoom, needsAudio, needsEndoscopy);

    public (bool Accepted, bool DuplicateOrder, int CompletedCount) CompleteVisit(
        int visitId, int roomNumber, string notes, string orderCode, string sha256)
    {
        lock (_lock)
        {
            var existingCodes = _orders.Where(o => o.VisitId == visitId).Select(o => o.OrderCode);
            bool dupOrder = !string.IsNullOrWhiteSpace(orderCode) && _followUp.HasDuplicateOrder(existingCodes, orderCode);

            int idx = _items.FindIndex(x => x.VisitId == visitId);
            if (idx >= 0)
            {
                _items[idx] = _items[idx] with { Status = "COMPLETED", Notes = notes };
            }

            if (_serving.TryGetValue(roomNumber, out var cur) && cur?.VisitId == visitId)
                _serving[roomNumber] = null;

            _completedByRoom[roomNumber] = _completedByRoom.GetValueOrDefault(roomNumber) + 1;

            var ticket = idx >= 0 ? _items[idx] : null;
            string ticketLabel = ticket is not null ? $"P{ticket.RoomNumber}-{ticket.TicketNumber}" : $"V-{visitId}";
            string patientName = ticket?.PatientName ?? $"BN #{visitId}";
            _prescriptions.Add(new PrescriptionItem(visitId, ticketLabel, patientName, "Cefuroxime 250mg", "1 viên x 2/ngày", "WAITING"));

            return (true, dupOrder, _completedByRoom[roomNumber]);
        }
    }

    public StoredOrder RecordOrder(int visitId, string orderCode, string savedPath, string sha256, long bytes, bool verified)
    {
        lock (_lock)
        {
            var rec = new StoredOrder(visitId, orderCode, savedPath, sha256, bytes, verified, DateTime.UtcNow);
            _orders.Add(rec);
            return rec;
        }
    }

    public IReadOnlyList<PrescriptionItem> GetPrescriptions()
    {
        lock (_lock) return _prescriptions.ToList();
    }

    public bool DispensePrescription(int visitId)
    {
        lock (_lock)
        {
            int idx = _prescriptions.FindIndex(p => p.VisitId == visitId);
            if (idx < 0) return false;
            _prescriptions[idx] = _prescriptions[idx] with { Status = "DISPENSED" };
            return true;
        }
    }

    public object GetHistory(int? visitIdFilter)
    {
        lock (_lock)
        {
            var visits = _items
                .Where(x => visitIdFilter is null || x.VisitId == visitIdFilter.Value)
                .Select(x => new { x.VisitId, x.RoomNumber, x.TicketNumber, x.PatientName, x.QueueType, x.Status, Notes = x.Notes ?? "" });
            var orders = _orders
                .Where(o => visitIdFilter is null || o.VisitId == visitIdFilter.Value);
            return new { visits, orders };
        }
    }

    public object GetDailySummaryD7()
    {
        lock (_lock)
        {
            return new
            {
                totalRegistered = _items.Count,
                waitingCount = _items.Count(x => x.Status == "WAITING"),
                calledCount = _items.Count(x => x.Status == "CALLED"),
                completedCount = _items.Count(x => x.Status == "COMPLETED"),
                completedByRoom = _completedByRoom.ToDictionary(k => k.Key.ToString(), v => v.Value),
                uniqueOrders = _orders.Select(o => $"{o.VisitId}:{o.OrderCode}").Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                verifiedUploads = _orders.Count(o => o.Verified)
            };
        }
    }

    public object GetSnapshot()
    {
        lock (_lock)
        {
            return new
            {
                waiting = _items.Where(x => x.Status == "WAITING").OrderBy(x => x.RoomNumber).ThenBy(x => x.TicketNumber),
                serving = _serving.ToDictionary(k => k.Key.ToString(), v => v.Value)
            };
        }
    }
}
