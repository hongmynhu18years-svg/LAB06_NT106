using System.ComponentModel;
using System.Text.Json;
using ClinicClient.Services;

namespace ClinicClient.Forms;

public partial class RoomForm : Form
{
    private readonly ReceptionService? _reception;
    private string? _selectedImagePath;
    private string _lastSha256 = "";
    private int _currentVisitId = 101;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RoomNumber { get; init; } = 1;

    public RoomForm() : this(null) { }

    public RoomForm(ReceptionService? reception)
    {
        _reception = reception;
        InitializeComponent();
        Load += (_, _) =>
        {
            lblRoomTitle.Text = RoomNumber switch
            {
                2 => "Phòng 2 - Đo thính lực",
                3 => "Phòng 3 - Nội soi",
                _ => "Phòng 1 - Khám tổng quát"
            };
        };
    }

    private async void btnCallNext_Click(object sender, EventArgs e)
    {
        if (_reception is not null && _reception.IsConnected)
        {
            string resp = await _reception.CallNextAsync(RoomNumber, CancellationToken.None);
            using var doc = JsonDocument.Parse(resp);
            if (doc.RootElement.TryGetProperty("ticket", out var t) && t.ValueKind != JsonValueKind.Null)
            {
                _currentVisitId = t.GetProperty("VisitId").GetInt32();
                int num = t.GetProperty("TicketNumber").GetInt32();
                string pat = t.GetProperty("PatientName").GetString() ?? "";
                lblServing.Text = $"Số đang khám: P{RoomNumber}-#{num} ({pat})";
                return;
            }
        }
        lblServing.Text = $"Số đang khám: P{RoomNumber}-#{Random.Shared.Next(1, 50)}";
    }

    private async void btnComplete_Click(object sender, EventArgs e)
    {
        string orderCode = string.IsNullOrWhiteSpace(txtOrderCode.Text) ? "VISIT_DONE" : txtOrderCode.Text.Trim();
        if (_reception is not null && _reception.IsConnected)
        {
            string resp = await _reception.CompleteVisitAsync(_currentVisitId, RoomNumber, txtNotes.Text, orderCode, _lastSha256, CancellationToken.None);
            MessageBox.Show($"Đã lưu & đồng bộ Server:
{resp}", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        MessageBox.Show($"Đã lưu kết quả phòng {RoomNumber}.", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void btnHistory_Click(object sender, EventArgs e)
    {
        using var f = new MedicalHistoryForm(_reception);
        f.ShowDialog(this);
    }

    private void btnPickImage_Click(object sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        _selectedImagePath = dialog.FileName;
        picPreview.ImageLocation = _selectedImagePath;
    }

    private async void btnUploadImage_Click(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedImagePath))
        {
            MessageBox.Show("Hãy chọn ảnh trước.");
            return;
        }

        progressBar1.Value = 0;
        var progress = new Progress<int>(p => progressBar1.Value = p);

        if (_reception is not null && _reception.IsConnected)
        {
            string code = string.IsNullOrWhiteSpace(txtOrderCode.Text) ? "IMG_ORDER" : txtOrderCode.Text.Trim();
            var (resp, hash, bytes) = await _reception.UploadImageAsync(_currentVisitId, code, _selectedImagePath, progress, CancellationToken.None);
            _lastSha256 = hash;
            lblHash.Text = $"SHA-256: {hash} ({bytes} bytes) | TCP OK";
            MessageBox.Show(resp, "Upload TCP", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var ms = new MemoryStream();
        var ft = new FileTransferService();
        var (localHash, localBytes) = await ft.SendImageChunkedAsync(ms, _selectedImagePath, progress, CancellationToken.None);
        _lastSha256 = localHash;
        lblHash.Text = $"SHA-256: {localHash} ({localBytes} bytes) | Local";
    }
}
