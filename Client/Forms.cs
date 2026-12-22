using System.Drawing;
using System.Windows.Forms;
using Shared;
using WinTimer = System.Windows.Forms.Timer;

namespace Client;

internal record ComboItem(long Id, string Text) { public override string ToString() => Text; }

internal static class Ui
{
    public static Button Btn(string text, int width = 150) =>
        new() { Text = text, Width = width, Height = 32, Margin = new Padding(3) };

    public static Label Lbl(string text, bool bold = false) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(4, 9, 4, 3),
        Font = bold ? new Font(SystemFonts.DefaultFont, FontStyle.Bold) : SystemFonts.DefaultFont
    };

    public static DataGridView MakeGrid(params (string Name, string Header, int Weight)[] cols)
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Color.White
        };
        foreach (var (name, header, weight) in cols)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight };
            g.Columns.Add(c);
        }
        return g;
    }

    public static long SelectedVisitId(DataGridView g) =>
        g.CurrentRow?.Tag is VisitDto v ? v.Id : 0;

    public static VisitDto? SelectedVisit(DataGridView g) =>
        g.CurrentRow?.Tag as VisitDto;

    public static void FillVisits(DataGridView g, IEnumerable<VisitDto> rows)
    {
        long keepId = SelectedVisitId(g);
        g.SuspendLayout();
        g.Rows.Clear();
        int keepIdx = -1;
        foreach (var v in rows)
        {
            string pos = v.P1Position > 0 ? $"#{v.P1Position}" : "";
            string done = $"{(v.HasHearingDone ? "TL " : "")}{(v.HasEndoscopyDone ? "NS" : "")}".Trim();
            int idx = g.Rows.Add(
                Labels.Ticket(v.QueueNumber, v.VisitType),
                v.PatientName,
                v.VisitType == "APPT" ? "Hẹn" : "Vãng lai",
                Labels.StatusText(v.Status),
                pos,
                done);
            g.Rows[idx].Tag = v;
            if (v.Id == keepId) keepIdx = idx;
        }
        if (keepIdx >= 0) g.Rows[keepIdx].Selected = true;
        if (keepIdx >= 0) g.CurrentCell = g.Rows[keepIdx].Cells[0];
        g.ResumeLayout();
    }

    public static DataGridView MakeVisitGrid() => MakeGrid(
        ("ticket", "Số TT", 14),
        ("name", "Bệnh nhân", 28),
        ("type", "Loại", 14),
        ("status", "Trạng thái", 26),
        ("pos", "VT P1", 10),
        ("done", "Đã làm", 10));
}

public sealed class LauncherForm : Form
{
    private readonly TextBox _host = new() { Text = "127.0.0.1", Width = 180 };
    private readonly TextBox _port = new() { Text = "5000", Width = 80 };
    private readonly ComboBox _role = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };

    public string Host => _host.Text.Trim();
    public int Port => int.TryParse(_port.Text.Trim(), out var p) ? p : 5000;
    public string Role => _role.SelectedIndex switch
    {
        0 => "RECEPTION",
        1 => "P1",
        2 => "P2",
        3 => "P3",
        _ => "P4"
    };

    public LauncherForm()
    {
        Text = "Clinic App - Chọn vai trò";
        Width = 360;
        Height = 210;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        _role.Items.AddRange(new object[]
        {
            "Quầy nhận bệnh",
            "Phòng 1 - Bác sĩ khám",
            "Phòng 2 - Đo thính lực",
            "Phòng 3 - Nội soi",
            "Phòng 4 - Quầy thuốc"
        });
        _role.SelectedIndex = 0;

        var ok = Ui.Btn("Mở cửa sổ", 130);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        AcceptButton = ok;

        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown };
        var addr = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        addr.Controls.AddRange(new Control[] { Ui.Lbl("IP:"), _host, Ui.Lbl("Port:"), _port });
        p.Controls.Add(addr);
        p.Controls.Add(Ui.Lbl("Chọn cửa sổ máy khách:"));
        p.Controls.Add(_role);
        p.Controls.Add(ok);
        Controls.Add(p);
    }
}

public abstract class BaseClinicForm : Form
{
    protected readonly ClinicClient Api;
    protected readonly Label StatusLbl = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6, 4, 0, 0), BackColor = Color.WhiteSmoke };
    private readonly WinTimer _timer = new() { Interval = 1500 };
    private bool _polling;
    private string _lastSnap = "";
    protected bool ClosingNow;
    protected StateRes? LastState;

    protected BaseClinicForm(string title, ClinicClient api, int w = 1080, int h = 660)
    {
        Text = $"{title} [{api.Endpoint}]";
        Api = api;
        Width = w;
        Height = h;
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(StatusLbl);

        _timer.Tick += async (_, _) => await PollAsync();
        Shown += async (_, _) => { await PollAsync(); _timer.Start(); };
        FormClosing += (_, _) => { ClosingNow = true; _timer.Stop(); Api.Dispose(); };
    }

    protected async Task PollAsync(bool force = false)
    {
        if (_polling || ClosingNow) return;
        _polling = true;
        try
        {
            var res = await Api.CallAsync<StateRes>("GET_STATE");
            if (ClosingNow) return;
            if (!res.Ok || res.Data is null)
            {
                StatusLbl.Text = $"Mất kết nối ({Api.Endpoint}) - đang tự nối lại... | {res.Error}";
                StatusLbl.ForeColor = Color.Firebrick;
                return;
            }

            LastState = res.Data;
            var snap = System.Text.Json.JsonSerializer.Serialize(res.Data);
            if (force || snap != _lastSnap)
            {
                _lastSnap = snap;
                RenderState(res.Data);
            }

            StatusLbl.ForeColor = Color.DarkGreen;
            StatusLbl.Text = $"Đã kết nối {Api.Endpoint} | Luật D1 streak hẹn: {res.Data.ApptStreak}/2 | D2 lượt trước là Quay lại: {(res.Data.LastWasReturn ? "Có" : "Không")} | Tổng lượt khám: {res.Data.Visits.Count}";
        }
        finally { _polling = false; }
    }

    protected abstract void RenderState(StateRes st);

    protected static void ShowErr(string msg) => MessageBox.Show(msg, "Thông báo từ máy chủ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    protected static void ShowOk(string msg) => MessageBox.Show(msg, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
}

public sealed class ReceptionForm : BaseClinicForm
{
    private readonly ComboBox _patientCb = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly TextBox _name = new() { Width = 170 };
    private readonly TextBox _phone = new() { Width = 110 };
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly Label _keyLbl = Ui.Lbl("", false);
    private readonly Label _msgLbl = Ui.Lbl("Sẵn sàng.", true);
    private readonly DataGridView _grid = Ui.MakeVisitGrid();
    private string _pendingKey = Guid.NewGuid().ToString();
    private string _lastPatientsSnap = "";
    private bool _batchRunning;

    public ReceptionForm(ClinicClient api) : base("Quầy nhận bệnh", api)
    {
        _type.Items.AddRange(new object[] { "APPT (Có hẹn)", "WALKIN (Vãng lai)" });
        _type.SelectedIndex = 1;
        _patientCb.Items.Add(new ComboItem(0, "-- Bệnh nhân mới --"));
        _patientCb.SelectedIndex = 0;

        var regBtn = Ui.Btn("Đăng ký cấp số", 130);
        var batchBtn = Ui.Btn("Đăng ký 10 BN", 125);
        var newKeyBtn = Ui.Btn("Đổi khóa mới", 110);
        regBtn.Click += async (_, _) => await RegisterOneAsync();
        batchBtn.Click += async (_, _) => await RegisterBatch10Async(batchBtn);
        newKeyBtn.Click += (_, _) => { _pendingKey = Guid.NewGuid().ToString(); UpdateKeyLabel(); };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[]
        {
            Ui.Lbl("Chọn BN:"), _patientCb,
            Ui.Lbl("Tên mới:"), _name,
            Ui.Lbl("SĐT:"), _phone,
            Ui.Lbl("Loại:"), _type,
            regBtn, batchBtn, newKeyBtn
        });

        var info = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 4), FlowDirection = FlowDirection.TopDown };
        info.Controls.Add(_keyLbl);
        info.Controls.Add(_msgLbl);
        UpdateKeyLabel();

        Controls.Add(_grid);
        Controls.Add(info);
        Controls.Add(top);
    }

    private void UpdateKeyLabel() => _keyLbl.Text = $"Khóa chống trùng đang giữ (D5): {_pendingKey}";

    private async Task RegisterOneAsync()
    {
        long pid = (_patientCb.SelectedItem as ComboItem)?.Id ?? 0;
        string visitType = _type.SelectedIndex == 0 ? "APPT" : "WALKIN";
        var req = new RegisterReq(_pendingKey, pid, _name.Text.Trim(), _phone.Text.Trim(), visitType);

        var res = await Api.CallAsync<RegisterRes>("REGISTER", req, timeoutSec: 5);
        if (!res.Ok || res.Data is null)
        {
            // D5: giữ nguyên _pendingKey khi mất mạng để bấm lại lần 2, 3 vẫn ra đúng 1 số
            _msgLbl.ForeColor = Color.Firebrick;
            _msgLbl.Text = $"Chưa nhận được xác nhận (giữ nguyên khóa để bấm lại): {res.Error}";
            return;
        }

        var d = res.Data;
        _msgLbl.ForeColor = Color.DarkGreen;
        _msgLbl.Text = $"Số: {Labels.Ticket(d.QueueNumber, visitType)} -> {Labels.StatusText(d.Status)}{(d.Reused ? " [Đã trả lại đúng số cũ - không cấp trùng]" : "")}";
        _pendingKey = Guid.NewGuid().ToString();
        _name.Clear();
        _phone.Clear();
        UpdateKeyLabel();
        await PollAsync(true);
    }

    private async Task RegisterBatch10Async(Button btn)
    {
        if (_batchRunning) return;
        _batchRunning = true;
        btn.Enabled = false;
        try
        {
            string tag = DateTime.Now.ToString("HHmmss");
            var pending = Enumerable.Range(1, 10)
                .Select(i => (Key: Guid.NewGuid().ToString(), Name: $"Batch-{tag}-{i:D2}"))
                .ToList();
            int done = 0;

            while (pending.Count > 0 && !ClosingNow)
            {
                var item = pending[0];
                var res = await Api.CallAsync<RegisterRes>("REGISTER", new RegisterReq(item.Key, 0, item.Name, "", "WALKIN"), timeoutSec: 4);
                if (res.Ok)
                {
                    pending.RemoveAt(0);
                    done++;
                    _msgLbl.ForeColor = Color.DarkGreen;
                    _msgLbl.Text = $"Đang đăng ký lô 10 BN: xong {done}/10...";
                }
                else
                {
                    _msgLbl.ForeColor = Color.DarkOrange;
                    _msgLbl.Text = $"Mất kết nối ở lô 10 BN ({done}/10), đang giữ khóa thử lại...";
                    await Task.Delay(500);
                }
            }
            if (!ClosingNow)
            {
                _msgLbl.Text = "Hoàn tất đăng ký lô 10 BN (không trùng, không mất số).";
                await PollAsync(true);
            }
        }
        finally { _batchRunning = false; btn.Enabled = true; }
    }

    protected override void RenderState(StateRes st)
    {
        Ui.FillVisits(_grid, st.Visits);

        var snap = string.Join("|", st.Patients.Select(p => $"{p.Id}:{p.Name}"));
        if (snap == _lastPatientsSnap) return;
        _lastPatientsSnap = snap;
        long keep = (_patientCb.SelectedItem as ComboItem)?.Id ?? 0;
        _patientCb.Items.Clear();
        _patientCb.Items.Add(new ComboItem(0, "-- Bệnh nhân mới --"));
        int sel = 0;
        for (int i = 0; i < st.Patients.Count; i++)
        {
            var p = st.Patients[i];
            _patientCb.Items.Add(new ComboItem(p.Id, $"#{p.Id} - {p.Name}"));
            if (p.Id == keep) sel = i + 1;
        }
        _patientCb.SelectedIndex = sel;
    }
}

public sealed class Room1Form : BaseClinicForm
{
    private readonly DataGridView _grid = Ui.MakeVisitGrid();
    private readonly CheckBox _showAll = new() { Text = "Hiện tất cả BN", AutoSize = true, Margin = new Padding(6, 9, 6, 3) };
    private readonly Label _curLbl = Ui.Lbl("Chưa chọn lượt khám.", true);
    private readonly TextBox _rxContent = new() { Width = 280, PlaceholderText = "Nội dung toa thuốc..." };
    private readonly ComboBox _nextOrder = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly TextBox _revisit = new() { Width = 100, Text = DateTime.Today.AddDays(7).ToString("yyyy-MM-dd") };
    private readonly DataGridView _recGrid = Ui.MakeGrid(("type", "Loại", 10), ("time", "Thời gian", 24), ("desc", "Mô tả", 26), ("file", "File", 20), ("sha", "SHA-256", 20));
    private readonly DataGridView _rxGrid = Ui.MakeGrid(("time", "Thời gian", 24), ("content", "Nội dung toa", 40), ("next", "Chỉ định lần sau", 18), ("revisit", "Tái khám", 18));
    private readonly PictureBox _pic = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Gainsboro };
    private readonly Label _fileLbl = Ui.Lbl("Chọn 1 dòng kết quả để tải ảnh & kiểm tra SHA-256.", false);
    private byte[] _lastFileBytes = [];
    private string _lastFileName = "";
    private long _activeVisitId;

    public Room1Form(ClinicClient api) : base("Phòng 1 - Bác sĩ khám", api, 1260, 740)
    {
        _nextOrder.Items.AddRange(new object[] { "Không chỉ định", "P2 (Đo thính lực)", "P3 (Nội soi)" });
        _nextOrder.SelectedIndex = 0;

        var callBtn = Ui.Btn("Gọi số P1", 110);
        var p2Btn = Ui.Btn("Chỉ định P2", 110);
        var p3Btn = Ui.Btn("Chỉ định P3", 110);
        var histBtn = Ui.Btn("Mở hồ sơ BN", 110);
        var rxBtn = Ui.Btn("Kê toa -> Quầy thuốc", 150);
        var saveBtn = Ui.Btn("Lưu file ảnh...", 120);

        callBtn.Click += async (_, _) =>
        {
            var res = await Api.CallAsync<VisitDto>("CALL_NEXT", new CallNextReq("P1"));
            if (!res.Ok) { ShowErr(res.Error); return; }
            if (res.Data is null) { ShowOk("Hàng chờ Phòng 1 đang trống."); return; }
            _activeVisitId = res.Data.Id;
            _curLbl.Text = $"Đang khám: {Labels.Ticket(res.Data.QueueNumber, res.Data.VisitType)} - {res.Data.PatientName} (VisitId={res.Data.Id})";
            await LoadHistoryAsync(res.Data.PatientId);
            await PollAsync(true);
        };

        // Không disable nút P2/P3 để có thể bấm thử từ chối chỉ định lần 2 (D3)
        p2Btn.Click += async (_, _) => await OrderAsync("P2");
        p3Btn.Click += async (_, _) => await OrderAsync("P3");
        histBtn.Click += async (_, _) =>
        {
            var v = Ui.SelectedVisit(_grid);
            if (v is not null) await LoadHistoryAsync(v.PatientId);
        };
        rxBtn.Click += async (_, _) => await PrescribeAsync();
        saveBtn.Click += (_, _) =>
        {
            if (_lastFileBytes.Length == 0) return;
            using var dlg = new SaveFileDialog { FileName = _lastFileName };
            if (dlg.ShowDialog() == DialogResult.OK) File.WriteAllBytes(dlg.FileName, _lastFileBytes);
        };
        _showAll.CheckedChanged += (_, _) => { if (LastState is not null) RenderState(LastState); };
        _grid.CellClick += async (_, _) =>
        {
            var v = Ui.SelectedVisit(_grid);
            if (v is null) return;
            _activeVisitId = v.Id;
            _curLbl.Text = $"Đang chọn: {Labels.Ticket(v.QueueNumber, v.VisitType)} - {v.PatientName} ({Labels.StatusText(v.Status)})";
            await LoadHistoryAsync(v.PatientId);
        };
        _recGrid.CellClick += async (_, _) => await PreviewSelectedRecordAsync();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[] { callBtn, p2Btn, p3Btn, histBtn, _showAll, _curLbl });

        var rxBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 4) };
        rxBar.Controls.AddRange(new Control[] { Ui.Lbl("Toa:"), _rxContent, Ui.Lbl("Lần sau:"), _nextOrder, Ui.Lbl("Tái khám:"), _revisit, rxBtn });

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 540 };
        split.Panel1.Controls.Add(_grid);

        var rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 260 };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var t1 = new TabPage("Kết quả P2/P3 (lịch sử)"); t1.Controls.Add(_recGrid);
        var t2 = new TabPage("Toa thuốc các lần trước"); t2.Controls.Add(_rxGrid);
        tabs.TabPages.Add(t1);
        tabs.TabPages.Add(t2);
        rightSplit.Panel1.Controls.Add(tabs);

        var fileBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        fileBar.Controls.AddRange(new Control[] { saveBtn, _fileLbl });
        rightSplit.Panel2.Controls.Add(_pic);
        rightSplit.Panel2.Controls.Add(fileBar);

        split.Panel2.Controls.Add(rightSplit);
        Controls.Add(split);
        Controls.Add(rxBar);
        Controls.Add(top);
    }

    private async Task OrderAsync(string room)
    {
        if (_activeVisitId <= 0) { ShowErr("Chưa chọn/gọi bệnh nhân."); return; }
        var res = await Api.CallAsync<VisitDto>("ORDER_TEST", new OrderTestReq(_activeVisitId, room));
        if (!res.Ok) { ShowErr(res.Error); return; }
        ShowOk($"Đã chỉ định bệnh nhân sang {room}.");
        await PollAsync(true);
    }

    private async Task PrescribeAsync()
    {
        if (_activeVisitId <= 0) { ShowErr("Chưa chọn/gọi bệnh nhân."); return; }
        string next = _nextOrder.SelectedIndex switch { 1 => "P2", 2 => "P3", _ => "" };
        var res = await Api.CallAsync<VisitDto>("PRESCRIBE", new PrescribeReq(_activeVisitId, _rxContent.Text.Trim(), next, _revisit.Text.Trim()));
        if (!res.Ok) { ShowErr(res.Error); return; }
        _rxContent.Clear();
        _nextOrder.SelectedIndex = 0;
        ShowOk("Đã kê toa và chuyển bệnh nhân sang quầy thuốc.");
        await PollAsync(true);
    }

    private async Task LoadHistoryAsync(long patientId)
    {
        var res = await Api.CallAsync<HistoryRes>("GET_HISTORY", new IdReq(patientId));
        if (!res.Ok || res.Data is null) { ShowErr(res.Error); return; }

        _recGrid.Rows.Clear();
        foreach (var r in res.Data.Records)
        {
            int idx = _recGrid.Rows.Add(r.Type, r.CreatedAt, r.Description, $"{r.FileName} ({r.FileSize / 1024} KB)", r.Sha256);
            _recGrid.Rows[idx].Tag = r;
        }
        _rxGrid.Rows.Clear();
        foreach (var p in res.Data.Prescriptions)
            _rxGrid.Rows.Add(p.CreatedAt, p.Content, p.NextVisitOrder == "" ? "-" : $"{p.NextVisitOrder}{(p.NextOrderUsed ? " (đã làm)" : "")}", p.RevisitDate);
    }

    private async Task PreviewSelectedRecordAsync()
    {
        if (_recGrid.CurrentRow?.Tag is not RecordDto r) return;
        _fileLbl.Text = "Đang tải file...";
        var res = await Api.CallAsync<FileMeta>("GET_FILE", new IdReq(r.Id), timeoutSec: 60);
        if (!res.Ok || res.Bin.Length == 0) { ShowErr(res.Error); _fileLbl.Text = "Tải file thất bại."; return; }

        _lastFileBytes = res.Bin;
        _lastFileName = res.Data?.FileName ?? r.FileName;
        string clientSha = Framing.Sha256Hex(res.Bin);
        bool match = string.Equals(clientSha, r.Sha256, StringComparison.OrdinalIgnoreCase);
        _fileLbl.ForeColor = match ? Color.DarkGreen : Color.Firebrick;
        _fileLbl.Text = $"{_lastFileName} ({res.Bin.Length} B) | SHA-256 {(match ? "KHỚP" : "LỆCH")}: {clientSha}";

        _pic.Image?.Dispose();
        _pic.Image = null;
        try
        {
            using var ms = new MemoryStream(res.Bin);
            using var tmp = Image.FromStream(ms);
            _pic.Image = new Bitmap(tmp);
        }
        catch { _fileLbl.Text += " (Không xem trước được định dạng này - bấm Lưu file để mở)"; }
    }

    protected override void RenderState(StateRes st)
    {
        var list = _showAll.Checked
            ? st.Visits
            : st.Visits.Where(v => v.Status is "IN_P1" or "WAIT_P1" or "WAIT_P1_RETURN");
        Ui.FillVisits(_grid, list);
    }
}

public sealed class Room23Form : BaseClinicForm
{
    private readonly string _room;
    private readonly DataGridView _grid = Ui.MakeVisitGrid();
    private readonly TextBox _desc = new() { Width = 280, PlaceholderText = "Mô tả kết quả..." };
    private readonly Label _fileLbl = Ui.Lbl("Chưa chọn file.", false);
    private readonly Label _shaLbl = Ui.Lbl("", true);
    private string _pickedPath = "";

    public Room23Form(ClinicClient api, string room)
        : base(room == "P2" ? "Phòng 2 - Đo thính lực" : "Phòng 3 - Nội soi", api, 980, 580)
    {
        _room = room;
        var callBtn = Ui.Btn($"Gọi số {room}", 115);
        var pickBtn = Ui.Btn("Chọn file ảnh...", 130);
        var sendBtn = Ui.Btn("Gửi & Hoàn tất", 130);

        callBtn.Click += async (_, _) =>
        {
            var res = await Api.CallAsync<VisitDto>("CALL_NEXT", new CallNextReq(_room));
            if (!res.Ok) { ShowErr(res.Error); return; }
            if (res.Data is null) { ShowOk($"Hàng chờ {_room} đang trống."); return; }
            await PollAsync(true);
        };

        pickBtn.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "Ảnh/PDF|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.pdf|Tất cả|*.*" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _pickedPath = dlg.FileName;
            var fi = new FileInfo(_pickedPath);
            _fileLbl.Text = $"{fi.Name} ({fi.Length / 1024.0 / 1024.0:F2} MB)";
        };

        sendBtn.Click += async (_, _) =>
        {
            var v = Ui.SelectedVisit(_grid);
            if (v is null) { ShowErr("Chọn 1 bệnh nhân trong danh sách."); return; }
            if (string.IsNullOrEmpty(_pickedPath) || !File.Exists(_pickedPath)) { ShowErr("Chưa chọn file kết quả."); return; }

            sendBtn.Enabled = false;
            try
            {
                var bytes = await File.ReadAllBytesAsync(_pickedPath);
                var req = new UploadResultReq(v.Id, _room, _desc.Text.Trim(), Path.GetFileName(_pickedPath));
                var res = await Api.CallAsync<UploadResultRes>("UPLOAD_RESULT", req, bytes, timeoutSec: 60);
                if (!res.Ok || res.Data is null) { ShowErr(res.Error); return; }

                _shaLbl.Text = $"SHA-256: {res.Data.Sha256} | Đã lưu: {res.Data.SavedPath}";
                _desc.Clear();
                _pickedPath = "";
                _fileLbl.Text = "Chưa chọn file.";
                await PollAsync(true);
            }
            finally { sendBtn.Enabled = true; }
        };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[] { callBtn, Ui.Lbl("Mô tả:"), _desc, pickBtn, sendBtn, _fileLbl });
        var info = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 4) };
        info.Controls.Add(_shaLbl);

        Controls.Add(_grid);
        Controls.Add(info);
        Controls.Add(top);
    }

    protected override void RenderState(StateRes st)
    {
        var list = _room == "P2"
            ? st.Visits.Where(v => v.Status is "WAIT_P2" or "IN_P2")
            : st.Visits.Where(v => v.Status is "WAIT_P3" or "IN_P3");
        Ui.FillVisits(_grid, list);
    }
}

public sealed class PharmacyForm : BaseClinicForm
{
    private readonly DataGridView _grid = Ui.MakeVisitGrid();
    private readonly CheckBox _showAll = new() { Text = "Hiện tất cả BN (để test từ chối chưa có toa D7)", Checked = true, AutoSize = true, Margin = new Padding(8, 9, 6, 3) };

    public PharmacyForm(ClinicClient api) : base("Phòng 4 - Quầy thuốc", api, 960, 580)
    {
        var callBtn = Ui.Btn("Gọi số quầy thuốc", 150);
        var dispBtn = Ui.Btn("Phát thuốc", 120);

        callBtn.Click += async (_, _) =>
        {
            var res = await Api.CallAsync<VisitDto>("CALL_NEXT", new CallNextReq("P4"));
            if (!res.Ok) { ShowErr(res.Error); return; }
            if (res.Data is null) { ShowOk("Không còn bệnh nhân chờ quầy thuốc."); return; }
            await PollAsync(true);
        };

        dispBtn.Click += async (_, _) =>
        {
            var v = Ui.SelectedVisit(_grid);
            if (v is null) { ShowErr("Chọn 1 bệnh nhân trong danh sách."); return; }
            var res = await Api.CallAsync<VisitDto>("DISPENSE", new VisitIdReq(v.Id));
            if (!res.Ok) { ShowErr(res.Error); return; }
            ShowOk($"Đã phát thuốc cho {Labels.Ticket(v.QueueNumber, v.VisitType)} - {v.PatientName}.");
            await PollAsync(true);
        };

        _showAll.CheckedChanged += (_, _) => { if (LastState is not null) RenderState(LastState); };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.AddRange(new Control[] { callBtn, dispBtn, _showAll });

        Controls.Add(_grid);
        Controls.Add(top);
    }

    protected override void RenderState(StateRes st)
    {
        var list = _showAll.Checked
            ? st.Visits.OrderBy(v => v.Status is "READY_PHARMACY" or "WAIT_PHARMACY" ? 0 : 1).ThenBy(v => v.QueueNumber)
            : st.Visits.Where(v => v.Status is "READY_PHARMACY" or "WAIT_PHARMACY" or "DONE");
        Ui.FillVisits(_grid, list);
    }
}