using System.Data;
using System.Text.Json;
using ClinicClient.Services;

namespace ClinicClient.Forms;

public partial class ReceptionForm : Form
{
    private readonly ReceptionService _reception = new();
    private readonly DataTable _queueTable = new();

    public ReceptionForm()
    {
        InitializeComponent();
        InitQueueTable();
        _reception.ServerEventReceived += OnServerEvent;
        _reception.ConnectionLost += OnConnectionLost;
        FormClosed += (_, _) => _reception.Dispose();
    }

    private void InitQueueTable()
    {
        _queueTable.Columns.Add("Room", typeof(int));
        _queueTable.Columns.Add("Ticket", typeof(int));
        _queueTable.Columns.Add("Patient", typeof(string));
        _queueTable.Columns.Add("Type", typeof(string));
        _queueTable.Columns.Add("Status", typeof(string));
        dgvQueue.DataSource = _queueTable;
    }

    private bool EnsureConnected()
    {
        if (_reception.IsConnected) return true;
        MessageBox.Show("Hãy bấm 'D1: Kết nối' trước khi thao tác.", "Chưa kết nối", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    private async void btnConnect_Click(object sender, EventArgs e)
    {
        try
        {
            int port = int.Parse(txtPort.Text.Trim());
            await _reception.ConnectAsync(txtHost.Text.Trim(), port, CancellationToken.None);
            lblStatus.Text = _reception.IsConnected ? "Trạng thái: Connected" : "Trạng thái: Disconnected";
            txtLog.AppendText($"[D1 {DateTime.Now:HH:mm:ss}] Đã kết nối Server.{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void btnRegister_Click(object sender, EventArgs e)
    {
        if (!EnsureConnected()) return;
        try
        {
            string name = string.IsNullOrWhiteSpace(txtPatientName.Text) ? "Bệnh nhân lẻ" : txtPatientName.Text.Trim();
            string type = cmbVisitType.SelectedItem?.ToString() ?? "WALKIN";
            int room = Convert.ToInt32(cmbRoom.SelectedItem ?? 1);

            string key = Guid.NewGuid().ToString("N");
            string resp = await _reception.RegisterPatientAsync(key, 1, room, type, CancellationToken.None, name);
            txtLog.AppendText($"[D2 {DateTime.Now:HH:mm:ss}] {resp}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi đăng ký", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void btnCallNext_Click(object sender, EventArgs e)
    {
        if (!EnsureConnected()) return;
        try
        {
            int room = Convert.ToInt32(cmbRoom.SelectedItem ?? 1);
            string resp = await _reception.CallNextAsync(room, CancellationToken.None);
            txtLog.AppendText($"[D3 {DateTime.Now:HH:mm:ss}] {resp}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi gọi số", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void btnBatchDemo_Click(object sender, EventArgs e)
    {
        if (!EnsureConnected()) return;
        try
        {
            string type = cmbVisitType.SelectedItem?.ToString() ?? "WALKIN";
            int room = Convert.ToInt32(cmbRoom.SelectedItem ?? 1);
            string batchPrefix = $"BATCH-{DateTime.UtcNow:yyyyMMddHHmmss}";

            for (int i = 1; i <= 10; i++)
            {
                string key = $"{batchPrefix}-{i}";
                string resp = await _reception.RegisterPatientAsync(key, i, room, type, CancellationToken.None, $"BN Demo #{i}");
                txtLog.AppendText($"[D5 #{i}] {resp}{Environment.NewLine}");
            }

            // Test idempotency (gửi lại key #1)
            string dupResp = await _reception.RegisterPatientAsync($"{batchPrefix}-1", 1, room, type, CancellationToken.None, "BN Demo #1 (dup)");
            txtLog.AppendText($"[D5 DUP-CHECK] {dupResp}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi Demo D5", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void btnRouteD4_Click(object sender, EventArgs e)
    {
        if (!EnsureConnected()) return;
        try
        {
            int room = Convert.ToInt32(cmbRoom.SelectedItem ?? 1);
            string resp = await _reception.RoutePatientAsync(room, needsAudio: room == 1, needsEndoscopy: false, CancellationToken.None);
            txtLog.AppendText($"[D4] {resp}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi điều hướng D4", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void btnOpenRoomD6_Click(object sender, EventArgs e)
    {
        int room = Convert.ToInt32(cmbRoom.SelectedItem ?? 1);
        using var f = new RoomForm(_reception) { RoomNumber = room };
        f.ShowDialog(this);
    }

    private void btnPharmacyD7_Click(object sender, EventArgs e)
    {
        using var f = new PharmacyForm(_reception);
        f.ShowDialog(this);
    }

    private async void btnSummaryD7_Click(object sender, EventArgs e)
    {
        if (!EnsureConnected()) return;
        try
        {
            string resp = await _reception.GetSummaryAsync(CancellationToken.None);
            txtLog.AppendText($"[D7 SUMMARY] {resp}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Lỗi tổng hợp D7", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnConnectionLost(string reason)
    {
        if (InvokeRequired) { Invoke(() => OnConnectionLost(reason)); return; }
        lblStatus.Text = "Trạng thái: Disconnected";
        txtLog.AppendText($"[D1 LOST] {reason}{Environment.NewLine}");
    }

    public void OnServerEvent(string eventJson)
    {
        if (InvokeRequired)
        {
            Invoke(() => OnServerEvent(eventJson));
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(eventJson);
            var root = doc.RootElement;
            string ev = root.TryGetProperty("event", out var eProp) ? eProp.GetString() ?? "" : "";

            if (ev == "TICKET_CALLED" && root.TryGetProperty("ticket", out var tProp) && tProp.ValueKind != JsonValueKind.Null)
            {
                int room = tProp.GetProperty("RoomNumber").GetInt32();
                int num = tProp.GetProperty("TicketNumber").GetInt32();
                string pat = tProp.GetProperty("PatientName").GetString() ?? "";
                lblCurrentTicket.Text = $"Đang gọi: P{room}-#{num} ({pat})";
            }

            if (root.TryGetProperty("snapshot", out var snap) && snap.TryGetProperty("waiting", out var waiting))
            {
                _queueTable.Clear();
                foreach (var item in waiting.EnumerateArray())
                {
                    _queueTable.Rows.Add(
                        item.GetProperty("RoomNumber").GetInt32(),
                        item.GetProperty("TicketNumber").GetInt32(),
                        item.GetProperty("PatientName").GetString() ?? "",
                        item.GetProperty("QueueType").GetString() ?? "",
                        item.GetProperty("Status").GetString() ?? ""
                    );
                }
            }
        }
        catch { }
    }
}
