namespace PhongKham;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        var dlg = new Form { Text = "Kết nối", ClientSize = new Size(320, 140), StartPosition = FormStartPosition.CenterScreen };
        var host = new TextBox { Left = 110, Top = 15, Width = 190, Text = "127.0.0.1" };
        var role = new ComboBox { Left = 110, Top = 50, Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
        role.Items.AddRange(new object[] { "Quầy nhận bệnh", "Phòng 1 - Khám", "Phòng 2 - Thính lực", "Phòng 3 - Nội soi", "Quầy thuốc" });
        role.SelectedIndex = 0;
        var ok = new Button { Left = 110, Top = 90, Width = 100, Height = 30, Text = "Mở", DialogResult = DialogResult.OK };
        dlg.Controls.AddRange(new Control[] {
            new Label { Left = 15, Top = 18, Text = "IP máy chủ", AutoSize = true },
            new Label { Left = 15, Top = 53, Text = "Vai trò", AutoSize = true }, host, role, ok });
        dlg.AcceptButton = ok;
        if (dlg.ShowDialog() != DialogResult.OK) return;

        string h = host.Text.Trim();
        BaseForm form = role.SelectedIndex switch
        {
            0 => new ReceptionForm(h),
            1 => new ExamForm(h),
            2 => new TestRoomForm(h, "P2"),
            3 => new TestRoomForm(h, "P3"),
            _ => new PharmacyForm(h)
        };
        form.Text = $"{role.Text} - máy chủ {h}";
        Application.Run(form);
    }
}
