namespace PhongKham;

class PharmacyForm : BaseForm
{
    readonly DataGridView _grid = Grid("Số", "Họ tên", "Trạng thái");
    readonly TextBox _rx = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Right, Width = 400 };

    public PharmacyForm(string host) : base(host)
    {
        Controls.Add(_grid);
        Controls.Add(_rx);
        Controls.Add(Bar(Btn("Có thuốc - gọi số", () => Send(new Request { Op = "ready", VisitId = SelectedId(_grid) })),
            Btn("Phát thuốc", () => Send(new Request { Op = "dispense", VisitId = SelectedId(_grid) }))));
        _grid.BringToFront();
        _grid.CellClick += async (_, _) => await ShowRx();
    }

    List<VisitDto> _visits = new();

    async Task ShowRx()
    {
        var v = _visits.FirstOrDefault(x => x.Id == SelectedId(_grid));
        if (v == null) return;
        var r = await Send(new Request { Op = "history", PatientId = v.PatientId }, quiet: true);
        if (r == null) return;
        var h = r.Value.res.History;
        _rx.Text = h[Math.Max(0, h.IndexOf("===== TOA", StringComparison.Ordinal))..];
    }

    // Hien ca nguoi chua co toa (o duoi) de thu lenh phat thuoc bi tu choi (D7)
    protected override void OnState(List<VisitDto> visits)
    {
        _visits = visits;
        Fill(_grid, visits.Where(v => v.Room != "DONE").OrderBy(v => v.Room == "THUOC" ? 0 : 1).ThenBy(v => v.Id)
            .Select(v => (v.Id, new object[] { v.Ticket, v.Name, v.Status })));
    }
}
