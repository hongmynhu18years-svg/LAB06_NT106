namespace PhongKham;

// Phan dung chung: gui lenh, cap nhat danh sach moi giay, dong thong bao.
class BaseForm : Form
{
    const int Port = 5000;
    readonly string _host;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly Label _net = new() { Dock = DockStyle.Bottom, Height = 22 };
    readonly Label _msg = new() { Dock = DockStyle.Bottom, Height = 44, Font = new Font("Segoe UI", 11, FontStyle.Bold) };
    bool _polling;

    protected BaseForm(string host)
    {
        _host = host;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1100, 700);
        Controls.Add(_msg);
        Controls.Add(_net);
        _timer.Tick += async (_, _) => await RefreshState();
        Shown += async (_, _) => { _timer.Start(); await RefreshState(); };
    }

    protected virtual void OnState(List<VisitDto> visits) { }

    protected async Task RefreshState()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var (res, _) = await Net.CallAsync(_host, Port, new Request { Op = "state" });
            if (IsDisposed) return;
            _net.Text = "● Đã kết nối";
            _net.ForeColor = Color.Green;
            OnState(res.Visits);
        }
        catch (Exception)
        {
            _net.Text = "● Mất kết nối máy chủ - đang tự nối lại...";
            _net.ForeColor = Color.Red;
        }
        finally { _polling = false; }
    }

    protected void Say(string text, bool ok = true)
    {
        _msg.Text = text;
        _msg.ForeColor = ok ? Color.DarkBlue : Color.Red;
    }

    // Tra ve null neu khong lien lac duoc. await nen giao dien khong bi dung.
    protected async Task<(Response res, byte[] data)?> Send(Request req, byte[]? data = null, bool quiet = false)
    {
        try
        {
            var result = await Net.CallAsync(_host, Port, req, data, data != null || req.Op == "download" ? 60 : 5);
            if (!quiet || !result.res.Ok) Say(result.res.Message, result.res.Ok);
            if (req.Op is not ("search" or "history" or "download")) await RefreshState();
            return result;
        }
        catch (Exception e)
        {
            Say("Chưa nhận được xác nhận (mất mạng hoặc máy chủ tắt). " + e.Message, false);
            return null;
        }
    }

    protected static Button Btn(string text, Func<Task> action)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        b.Click += async (_, _) => await action();
        return b;
    }

    protected static DataGridView Grid(params string[] columns)
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        foreach (var c in columns) g.Columns.Add(c, c);
        return g;
    }

    // Ve lai bang chi khi du lieu doi, va giu dong dang chon
    protected static void Fill(DataGridView g, IEnumerable<(int id, object[] cells)> rows)
    {
        var list = rows.ToList();
        var key = string.Join(";", list.Select(r => r.id + "|" + string.Join("|", r.cells)));
        if (key == g.Tag as string) return;
        g.Tag = key;
        int selected = SelectedId(g), scroll = g.FirstDisplayedScrollingRowIndex;
        g.Rows.Clear();
        foreach (var (id, cells) in list) g.Rows[g.Rows.Add(cells)].Tag = id;
        g.ClearSelection();
        foreach (DataGridViewRow r in g.Rows)
            if ((int)r.Tag! == selected) { g.CurrentCell = r.Cells[0]; r.Selected = true; }
        if (scroll >= 0 && scroll < g.Rows.Count) g.FirstDisplayedScrollingRowIndex = scroll;
    }

    protected static int SelectedId(DataGridView g) => g.SelectedRows.Count > 0 ? (int)g.SelectedRows[0].Tag! : 0;

    protected static FlowLayoutPanel Bar(params Control[] controls)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        p.Controls.AddRange(controls);
        return p;
    }

    protected static Label Lbl(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
}
