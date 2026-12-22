using System.Net.Sockets;
using Clinic.Shared;

namespace Lab06;

public partial class Client : Form
{
    readonly TextBox ipBox = new() { Text = "127.0.0.1", Width = 140 };
    readonly Button connectButton = new() { Text = "Kết nối", AutoSize = true };
    readonly TextBox nameBox = new() { Width = 220 };
    readonly CheckBox apptBox = new() { Text = "Có hẹn", AutoSize = true };
    readonly CheckBox oldAudioBox = new() { Text = "Chỉ định cũ: thính lực", AutoSize = true };
    readonly CheckBox oldEndoBox = new() { Text = "Chỉ định cũ: nội soi", AutoSize = true };
    readonly TabControl tabs = new() { Dock = DockStyle.Top, Height = 100, Enabled = false };
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
    };
    readonly Label status = new() { Dock = DockStyle.Bottom, Text = "Chưa kết nối", Height = 28 };
    readonly SemaphoreSlim writeLock = new(1);
    NetworkStream? stream;
    readonly Dictionary<string, Msg> pending = new(); // lệnh chưa được xác nhận
    readonly System.Windows.Forms.Timer pingTimer = new() { Interval = 3000 };

    public Client()
    {
        InitializeComponent();
        Text = "Phòng khám Tai Mũi Họng";
        BuildUi();
        pingTimer.Tick += async (s, e) => await SendAsync(new Msg("ping", Guid.NewGuid()));
        pingTimer.Start();
    }

    // Giữ cả hai để Designer gọi tên nào cũng được
    void Phongkham1_Load(object? sender, EventArgs e) { }
    void Client_Load(object? sender, EventArgs e) { }

    void BuildUi()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        top.Controls.AddRange(new Control[]
            { new Label { Text = "IP máy chủ", AutoSize = true }, ipBox, connectButton });
        connectButton.Click += Connect_Click;

        AddTab("Tiếp nhận", nameBox, apptBox, oldAudioBox, oldEndoBox, MakeButton("Đăng ký", async () =>
        {
            await Submit(new Msg("register", Guid.NewGuid(), nameBox.Text, apptBox.Checked,
                OldAudio: oldAudioBox.Checked, OldEndo: oldEndoBox.Checked));
        }), MakeButton("Đăng ký 10 bệnh nhân", RegisterTen));
        AddTab("Phòng 1",
            Command("Gọi tiếp", "call", 1),
            Command("Chỉ định đo thính lực", "order", 2),
            Command("Chỉ định nội soi", "order", 3),
            Command("Khám xong, ra toa", "prescribe", 1),
            MakeButton("Xem lịch sử", ShowHistory));
        AddTab("Phòng 2", Command("Gọi tiếp", "call", 2), Command("Đã đo thính lực", "finish", 2),
            MakeButton("Tải thính lực đồ", UploadFiles));
        AddTab("Phòng 3", Command("Gọi tiếp", "call", 3), Command("Đã nội soi", "finish", 3),
            MakeButton("Tải ảnh nội soi", UploadFiles));
        AddTab("Quầy thuốc", Command("Mời lấy thuốc", "ready", 4), Command("Đã phát thuốc", "dispense", 4));

        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;

        // Control Fill phải thêm trước, các control Dock cạnh thêm sau
        Controls.Add(grid);
        Controls.Add(tabs);
        Controls.Add(top);
        Controls.Add(status);
    }

    // Nút gửi lệnh, kèm số phiếu của dòng đang chọn
    Button Command(string text, string type, int room) => MakeButton(text, () =>
        Submit(new Msg(type, Guid.NewGuid(), Room: room,
            Ticket: room == 4 ? (grid.CurrentRow?.DataBoundItem as PatientDto)?.Ticket : null)));

    void AddTab(string title, params Control[] controls)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill };
        panel.Controls.AddRange(controls);
        var page = new TabPage(title);
        page.Controls.Add(panel);
        tabs.TabPages.Add(page);
    }

    static Button MakeButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += async (s, e) => await action();
        return button;
    }

    async void Connect_Click(object? sender, EventArgs e)
    {
        connectButton.Enabled = false;
        var ip = ipBox.Text.Trim();
        int wait = 1;
        while (!IsDisposed)
        {
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(ip, 5000).WaitAsync(TimeSpan.FromSeconds(3));
                stream = tcp.GetStream();
                tabs.Enabled = true;
                status.Text = "Đã kết nối";
                wait = 1;
                await SendAsync(new Msg("hello", Guid.NewGuid()));
                foreach (var old in pending.Values.ToList()) // gửi lại, GIỮ NGUYÊN RequestId
                    await SendAsync(old);

                while (true)
                {
                    // Im lặng quá 10 giây coi như đứt mạng
                    var m = await Frame.ReadAsync(stream).WaitAsync(TimeSpan.FromSeconds(10));
                    if (m.Type == "snapshot") ShowPatients(m.Patients);
                    else if (m.Type == "result") HandleResult(m);
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                status.Text = $"Mất kết nối, thử lại sau {wait}s ({pending.Count} lệnh đang chờ): {ex.Message}";
            }
            stream = null;
            await Task.Delay(wait * 1000);
            wait = Math.Min(wait * 2, 5);
        }
    }

    void ShowPatients(List<PatientDto>? patients)
    {
        var selected = (grid.CurrentRow?.DataBoundItem as PatientDto)?.Ticket;
        grid.DataSource = patients;
        foreach (DataGridViewRow row in grid.Rows)
            if ((row.DataBoundItem as PatientDto)?.Ticket == selected)
                grid.CurrentCell = row.Cells[0];
    }

    void HandleResult(Msg result)
    {
        var item = pending.FirstOrDefault(x => x.Value.RequestId == result.RequestId);
        if (item.Key == null) return;
        pending.Remove(item.Key);
        status.Text = result.Error
            ?? (item.Value.Type == "register" ? $"{item.Value.Name}: số {result.Ticket}" : "Thành công");
        if (result.Error == null && item.Value.Type == "register" && item.Value.Name == nameBox.Text)
        {
            nameBox.Clear();
            apptBox.Checked = oldAudioBox.Checked = oldEndoBox.Checked = false;
        }
    }

    // Thao tác chưa được xác nhận mà bấm lại thì dùng lại đúng lệnh cũ
    Task Submit(Msg m)
    {
        var key = $"{m.Type}|{m.Room}|{m.Ticket}|{m.Name}|{m.HasAppointment}|{m.OldAudio}|{m.OldEndo}";
        if (!pending.TryGetValue(key, out var msg)) pending[key] = msg = m;
        status.Text = "Đang chờ máy chủ xác nhận...";
        return SendAsync(msg);
    }

    async Task RegisterTen()
    {
        var batch = $"{Environment.MachineName}-{Environment.ProcessId}-{DateTime.Now:HHmmss}";
        var list = Enumerable.Range(1, 10)
            .Select(i => new Msg("register", Guid.NewGuid(), $"BN {batch}-{i}", true)).ToList();
        foreach (var m in list) pending[m.RequestId.ToString()] = m; // ghi hết vào hàng chờ trước
        foreach (var m in list) await SendAsync(m);
    }

    async Task SendAsync(Msg m)
    {
        if (stream == null) return;
        await writeLock.WaitAsync();
        try { if (stream != null) await Frame.WriteAsync(stream, m); }
        catch (Exception ex) { status.Text = "Gửi lỗi, sẽ gửi lại: " + ex.Message; }
        finally { writeLock.Release(); }
    }
}