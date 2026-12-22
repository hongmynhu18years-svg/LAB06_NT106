using System.Data;
using System.Text.Json;
using ClinicClient.Services;

namespace ClinicClient.Forms;

public partial class PharmacyForm : Form
{
    private readonly ReceptionService? _reception;
    private readonly DataTable _table = new();

    public PharmacyForm() : this(null) { }

    public PharmacyForm(ReceptionService? reception)
    {
        _reception = reception;
        InitializeComponent();
        _table.Columns.Add("VisitId");
        _table.Columns.Add("Ticket");
        _table.Columns.Add("Patient");
        _table.Columns.Add("Prescription");
        _table.Columns.Add("Status");
        dgvQueue.DataSource = _table;
        Load += async (_, _) => await RefreshPrescriptionsAsync();
    }

    private async Task RefreshPrescriptionsAsync()
    {
        _table.Rows.Clear();
        if (_reception is not null && _reception.IsConnected)
        {
            string json = await _reception.GetPrescriptionsAsync(CancellationToken.None);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("prescriptions", out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    _table.Rows.Add(
                        item.GetProperty("VisitId").GetInt32(),
                        item.GetProperty("Ticket").GetString(),
                        item.GetProperty("PatientName").GetString(),
                        item.GetProperty("Medication").GetString(),
                        item.GetProperty("Status").GetString()
                    );
                }
                return;
            }
        }
        _table.Rows.Add("101", "P4-1", "Nguyễn Văn A", "Amoxicillin 500mg", "WAITING");
    }

    private async void btnDispense_Click(object sender, EventArgs e)
    {
        if (dgvQueue.CurrentRow is null) return;
        string rawId = dgvQueue.CurrentRow.Cells["VisitId"].Value?.ToString() ?? "101";
        if (int.TryParse(rawId, out int visitId) && _reception is not null && _reception.IsConnected)
        {
            await _reception.DispensePrescriptionAsync(visitId, CancellationToken.None);
            await RefreshPrescriptionsAsync();
            return;
        }
        dgvQueue.CurrentRow.Cells["Status"].Value = "DISPENSED";
    }
}
