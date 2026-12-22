namespace PhongKham;

// Khung chung cho phong 1, 2, 3: hang cho ben trai, benh nhan dang kham ben phai.
abstract class RoomForm : BaseForm
{
    protected readonly string Room;
    protected VisitDto? Current;
    protected readonly Panel Work = new() { Dock = DockStyle.Fill };
    readonly DataGridView _queue = Grid("Thứ tự", "Số", "Họ tên", "Trạng thái");
    readonly Label _current = new() { AutoSize = true, Font = new Font("Segoe UI", 16, FontStyle.Bold), Padding = new Padding(10, 0, 0, 0) };

    protected RoomForm(string host, string room) : base(host)
    {
        Room = room;
        var left = new Panel { Dock = DockStyle.Left, Width = 420 };
        left.Controls.Add(_queue);
        var splitter = new Splitter { Dock = DockStyle.Left };
        var top = Bar(Btn("Gọi số tiếp", () => Send(new Request { Op = "call", Room = Room })), _current);
        Controls.Add(Work);
        Controls.Add(splitter);
        Controls.Add(left);
        Controls.Add(top);
        Work.BringToFront();
    }

    protected virtual void OnPatientChanged() { }

    protected override void OnState(List<VisitDto> visits)
    {
        Fill(_queue, visits.Where(v => v.Room == Room && v.State == "CHO").OrderBy(v => v.Position)
            .Select(v => (v.Id, new object[] { v.Position, v.Ticket, v.Name, v.Status })));
        var now = visits.FirstOrDefault(v => v.Room == Room && v.State == "DANG");
        var changed = now?.Id != Current?.Id;
        Current = now;
        _current.Text = now == null ? "Đang trống" : $"Đang khám: {now.Ticket} - {now.Name}";
        if (changed) OnPatientChanged();
    }

    // Lenh gan voi benh nhan dang kham
    protected async Task<Response?> Act(Request req, byte[]? data = null)
    {
        if (Current == null) { Say("Chưa gọi bệnh nhân nào", false); return null; }
        req.VisitId = Current.Id;
        req.Room = req.Room == "" ? Room : req.Room;
        return (await Send(req, data))?.res;
    }
}

class ExamForm : RoomForm
{
    readonly TextBox _note = new() { Multiline = true, Width = 540, Height = 55 };
    readonly TextBox _rx = new() { Multiline = true, Width = 540, Height = 55 };
    readonly CheckBox _nextAudio = new() { Text = "Lần sau đo thính lực", AutoSize = true };
    readonly CheckBox _nextEndo = new() { Text = "Lần sau nội soi", AutoSize = true };
    readonly DateTimePicker _followUp = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    readonly TextBox _history = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    readonly ListBox _files = new() { Dock = DockStyle.Top, Height = 90, HorizontalScrollbar = true };
    readonly PictureBox _picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
    List<FileDto> _list = new();
    string? _opened;

    public ExamForm(string host) : base(host, "P1")
    {
        var right = new Panel { Dock = DockStyle.Right, Width = 300 };
        right.Controls.Add(_picture);
        right.Controls.Add(_files);
        var open = Btn("Mở tệp bằng ứng dụng ngoài", () =>
        {
            if (_opened != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_opened) { UseShellExecute = true });
            return Task.CompletedTask;
        });
        open.Dock = DockStyle.Bottom;
        right.Controls.Add(open);
        _picture.BringToFront();
        _files.SelectedIndexChanged += async (_, _) => await ShowFile();

        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        actions.Controls.AddRange(new Control[] {
            Lbl("Kết quả khám"), _note,
            Bar2(Btn("Lưu kết quả khám", async () => { if ((await Act(new Request { Op = "note", Text = _note.Text }))?.Ok == true) { _note.Clear(); await LoadHistory(); } }),
                 Btn("Chỉ định đo thính lực", async () => await Act(new Request { Op = "order", Room = "P2" })),
                 Btn("Chỉ định nội soi", async () => await Act(new Request { Op = "order", Room = "P3" }))),
            Lbl("Toa thuốc"), _rx,
            Bar2(_nextAudio, _nextEndo, Lbl("Tái khám"), _followUp),
            Bar2(Btn("Lưu toa thuốc", async () => { if ((await Act(RxRequest("saverx")))?.Ok == true) await LoadHistory(); }),
                 Btn("Đã khám xong → quầy thuốc", async () => await Act(RxRequest("prescribe")))) });

        Work.Controls.Add(_history);
        Work.Controls.Add(actions);
        Work.Controls.Add(right);
        _history.BringToFront();
        ClientSize = new Size(1300, 700);
    }

    static FlowLayoutPanel Bar2(params Control[] c)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        p.Controls.AddRange(c);
        return p;
    }

    Request RxRequest(string op) => new()
    {
        Op = op, Text = _rx.Text, NextAudio = _nextAudio.Checked, NextEndo = _nextEndo.Checked,
        FollowUp = _followUp.Checked ? _followUp.Value.ToString("yyyy-MM-dd") : ""
    };

    protected override async void OnPatientChanged()
    {
        _note.Clear(); _rx.Clear(); _nextAudio.Checked = _nextEndo.Checked = _followUp.Checked = false;
        await LoadHistory();
    }

    async Task LoadHistory()
    {
        var patient = Current?.PatientId ?? 0;
        _history.Text = ""; _files.Items.Clear(); _list = new(); _picture.Image = null; _opened = null;
        if (patient == 0) return;
        var r = await Send(new Request { Op = "history", PatientId = patient }, quiet: true);
        if (r == null || Current?.PatientId != patient) return;
        _history.Text = r.Value.res.History;
        _list = r.Value.res.Files;
        _files.Items.Clear();
        foreach (var f in _list) _files.Items.Add($"{f.Title} - {f.Name}");
    }

    async Task ShowFile()
    {
        if (_files.SelectedIndex < 0) return;
        var f = _list[_files.SelectedIndex];
        var r = await Send(new Request { Op = "download", FileId = f.Id }, quiet: true);
        if (r == null || !r.Value.res.Ok) return;
        var bytes = r.Value.data;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "phongkham", Guid.NewGuid().ToString("N")));
        _opened = Path.Combine(dir.FullName, Path.GetFileName(f.Name));
        await File.WriteAllBytesAsync(_opened, bytes);
        try { _picture.Image = Image.FromStream(new MemoryStream(bytes)); }
        catch (ArgumentException) { _picture.Image = null; }    // khong phai anh: bam "Mo tep"
        Say(hash == f.Sha256 ? $"Tệp nguyên vẹn. SHA256={hash}" : "Tệp bị hỏng khi truyền!", hash == f.Sha256);
    }
}

class TestRoomForm : RoomForm
{
    readonly TextBox _desc = new() { Multiline = true, Dock = DockStyle.Top, Height = 120 };

    public TestRoomForm(string host, string room) : base(host, room)
    {
        var done = room == "P2" ? "Đã đo thính lực xong" : "Đã nội soi xong";
        Work.Controls.Add(Bar(Btn("Chọn tệp kết quả và tải lên", Upload),
            Btn(done, async () => await Act(new Request { Op = "finish", Text = _desc.Text }))));
        Work.Controls.Add(_desc);
        var label = Lbl("Mô tả kết quả");
        label.Dock = DockStyle.Top;
        Work.Controls.Add(label);
    }

    protected override void OnPatientChanged() => _desc.Clear();

    async Task Upload()
    {
        if (Current == null) { Say("Chưa gọi bệnh nhân nào", false); return; }
        using var dlg = new OpenFileDialog { Multiselect = true };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var visit = Current;
        foreach (var path in dlg.FileNames)
        {
            if (new FileInfo(path).Length > Net.MaxData) { Say("Tệp quá 50 MB: " + path, false); continue; }
            var data = await File.ReadAllBytesAsync(path);
            Say($"Đang tải {Path.GetFileName(path)}...");
            var r = await Send(new Request { Op = "upload", VisitId = visit.Id, Room = Room, Name = Path.GetFileName(path), Text = _desc.Text }, data);
            if (r == null || !r.Value.res.Ok) return;
        }
    }
}
