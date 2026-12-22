namespace PhongKham;

class ReceptionForm : BaseForm
{
    readonly TextBox _name = new() { Width = 180 }, _year = new() { Width = 60 }, _phone = new() { Width = 110 }, _find = new() { Width = 160 };
    readonly CheckBox _hasAppt = new() { Text = "Có hẹn lúc", AutoSize = true };
    readonly DateTimePicker _time = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 70 };
    readonly ComboBox _found = new() { Width = 320, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly DataGridView _grid = Grid("Số", "Họ tên", "Trạng thái", "Thứ tự chờ", "Phòng 1", "Phòng 2", "Phòng 3");
    readonly ComboBox _filter = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label _counts = new() { AutoSize = true, Padding = new Padding(10, 6, 0, 0) };
    static readonly string[] Rooms = { "", "P1", "P2", "P3", "THUOC", "DONE" };
    readonly ListBox _log = new() { Dock = DockStyle.Bottom, Height = 110 };
    int _presses;
    List<PatientDto> _patients = new();
    int _patientId;
    // Ma yeu cau giu nguyen cho den khi thong tin tren form thay doi:
    // bam Dang ky 3 lan = gui cung 1 ma = may chu chi cap 1 so.
    string _reqId = Guid.NewGuid().ToString();

    public ReceptionForm(string host) : base(host)
    {
        void NewRequest(object? s, EventArgs e) => _reqId = Guid.NewGuid().ToString();
        foreach (var c in new Control[] { _name, _year, _phone }) c.TextChanged += NewRequest;
        _time.ValueChanged += NewRequest;
        _hasAppt.CheckedChanged += NewRequest;
        _hasAppt.CheckedChanged += (_, _) => { if (_hasAppt.Checked) _time.Value = DateTime.Now; };
        // Go ten khac = nguoi khac, tranh ghi de len ho so cu vua chon
        _name.TextChanged += (_, _) => _patientId = 0;

        _found.SelectedIndexChanged += (_, _) =>
        {
            if (_found.SelectedIndex < 0) return;
            var p = _patients[_found.SelectedIndex];
            _name.Text = p.Name; _year.Text = p.BirthYear.ToString(); _phone.Text = p.Phone;
            _patientId = p.Id;
        };

        _filter.Items.AddRange(new object[] { "Tất cả", "Phòng 1", "Phòng 2", "Phòng 3", "Quầy thuốc", "Đã về" });
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += async (_, _) => await RefreshState();

        Controls.Add(_grid);
        Controls.Add(Bar(Lbl("Xem danh sách"), _filter, _counts));
        Controls.Add(Bar(Lbl("Họ tên"), _name, Lbl("Năm sinh"), _year, Lbl("SĐT"), _phone, _hasAppt, _time,
            Btn("Đăng ký", Register), Btn("Lưu hồ sơ mới", () => SavePatient(false)), Btn("Cập nhật hồ sơ đã chọn", () => SavePatient(true)), Btn("Bệnh nhân mới", Clear), Btn("Đăng ký 10 bệnh nhân", RegisterTen)));
        Controls.Add(Bar(Lbl("Tìm hồ sơ cũ (tên/SĐT)"), _find, Btn("Tìm", Search), _found));
        Controls.Add(_log);
        _grid.BringToFront();
    }

    Task Clear()
    {
        _name.Text = _year.Text = _phone.Text = "";
        _hasAppt.Checked = false; _time.Value = DateTime.Now;
        _found.SelectedIndex = -1; _patientId = 0;
        _reqId = Guid.NewGuid().ToString();
        return Task.CompletedTask;
    }

    async Task Search()
    {
        var r = await Send(new Request { Op = "search", Text = _find.Text }, quiet: true);
        if (r == null) return;
        _patients = r.Value.res.Patients;
        _found.Items.Clear();
        foreach (var p in _patients) _found.Items.Add($"{p.Name} - {p.BirthYear} - {p.Phone}");
        Say($"Tìm thấy {_patients.Count} hồ sơ");
    }

    async Task Register()
    {
        int.TryParse(_year.Text, out var year);
        var press = ++_presses;
        // Chup lai noi dung luc bam: form co doi sau do thi yeu cau nay van giu nguyen
        var req = new Request
        {
            Op = "register", ReqId = _reqId, PatientId = _patientId, Name = _name.Text, BirthYear = year,
            Phone = _phone.Text, AppointmentTime = _hasAppt.Checked ? _time.Value.ToString("HH:mm") : ""
        };
        var res = await SendUntilAnswered(req);
        if (res != null) _log.Items.Insert(0, $"Lần bấm {press}: {res.Message}");
    }

    // Gui lai CUNG mot yeu cau den khi may chu tra loi -> khong mat, khong trung
    async Task<Response?> SendUntilAnswered(Request req)
    {
        while (!IsDisposed)
        {
            var r = await Send(req);
            if (r != null) return r.Value.res;
            await Task.Delay(1000);
        }
        return null;
    }

    async Task RegisterTen()
    {
        var tag = Guid.NewGuid().ToString("N")[..4];
        var requests = Enumerable.Range(1, 10).Select(i => new Request
        { Op = "register", Name = $"BN {tag}-{i}", BirthYear = 2000 }).ToList();
        int done = 0;
        foreach (var req in requests)
        {
            // Gui lai CUNG mot yeu cau den khi co xac nhan -> khong mat, khong trung
            var res = await SendUntilAnswered(req);
            if (res?.Ok == true) done++;
            Say($"Đăng ký hàng loạt: {done}/10");
            await Task.Delay(200);
        }
    }

    // Luu ho so ma khong cap so
    async Task SavePatient(bool update)
    {
        if (update && _found.SelectedIndex < 0) { Say("Hãy tìm và chọn hồ sơ cũ trước", false); return; }
        int.TryParse(_year.Text, out var year);
        await Send(new Request
        {
            Op = "savepatient", PatientId = update ? _patients[_found.SelectedIndex].Id : 0,
            Name = _name.Text, BirthYear = year, Phone = _phone.Text
        });
    }

    protected override void OnState(List<VisitDto> visits)
    {
        int Count(string room) => visits.Count(v => v.Room == room);
        _counts.Text = $"Phòng 1: {Count("P1")} | Phòng 2: {Count("P2")} | Phòng 3: {Count("P3")} | " +
                       $"Quầy thuốc: {Count("THUOC")} | Đã về: {Count("DONE")}";
        var room = Rooms[Math.Max(0, _filter.SelectedIndex)];
        Fill(_grid, visits.Where(v => room == "" || v.Room == room).Select(v => (v.Id, new object[]
            { v.Ticket, v.Name, v.Status, v.Position > 0 ? v.Position.ToString() : "", v.Exam, v.Audio, v.Endo })));
    }
}
