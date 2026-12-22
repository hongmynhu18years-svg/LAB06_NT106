using System.Data;
using System.Text.Json;
using ClinicClient.Services;

namespace ClinicClient.Forms;

public partial class MedicalHistoryForm : Form
{
    private readonly ReceptionService? _reception;

    public MedicalHistoryForm() : this(null) { }

    public MedicalHistoryForm(ReceptionService? reception)
    {
        _reception = reception;
        InitializeComponent();
    }

    private async void btnSearch_Click(object sender, EventArgs e)
    {
        var hist = new DataTable();
        hist.Columns.Add("VisitId");
        hist.Columns.Add("Room");
        hist.Columns.Add("Status");
        hist.Columns.Add("Notes");

        var rx = new DataTable();
        rx.Columns.Add("OrderCode");
        rx.Columns.Add("Sha256");
        rx.Columns.Add("Verified");

        if (_reception is not null && _reception.IsConnected)
        {
            int? vid = int.TryParse(txtPatientId.Text.Trim(), out var parsed) ? parsed : null;
            string json = await _reception.GetHistoryAsync(vid, CancellationToken.None);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("history", out var h))
            {
                foreach (var v in h.GetProperty("visits").EnumerateArray())
                    hist.Rows.Add(v.GetProperty("VisitId").GetInt32(), $"Phòng {v.GetProperty("RoomNumber").GetInt32()}", v.GetProperty("Status").GetString(), v.GetProperty("Notes").GetString());
                foreach (var o in h.GetProperty("orders").EnumerateArray())
                    rx.Rows.Add(o.GetProperty("OrderCode").GetString(), o.GetProperty("Sha256").GetString(), o.GetProperty("Verified").GetBoolean());
            }
        }
        else
        {
            hist.Rows.Add("101", "Phòng 1", "COMPLETED", "Viêm tai giữa nhẹ (offline)");
            rx.Rows.Add("AUDIO_TEST", "N/A", "False");
        }

        dgvHistory.DataSource = hist;
        dgvPrescriptions.DataSource = rx;
    }
}
