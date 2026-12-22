namespace ClinicClient.Forms;

partial class ReceptionForm
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null)) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        txtHost = new TextBox { Location = new Point(16, 16), Size = new Size(140, 27), Text = "127.0.0.1" };
        txtPort = new TextBox { Location = new Point(164, 16), Size = new Size(70, 27), Text = "9000" };
        btnConnect = new Button { Location = new Point(242, 15), Size = new Size(110, 29), Text = "D1: Kết nối" };
        lblStatus = new Label { Location = new Point(364, 20), Size = new Size(220, 24), Text = "Trạng thái: Disconnected" };
        lblCurrentTicket = new Label { Location = new Point(600, 14), Size = new Size(360, 34), Text = "Đang gọi: --", Font = new Font("Segoe UI", 12F, FontStyle.Bold) };

        var lblName = new Label { Location = new Point(16, 62), Size = new Size(80, 24), Text = "Họ tên BN:" };
        txtPatientName = new TextBox { Location = new Point(98, 58), Size = new Size(190, 27), PlaceholderText = "Nhập tên bệnh nhân" };

        var lblType = new Label { Location = new Point(298, 62), Size = new Size(50, 24), Text = "Loại:" };
        cmbVisitType = new ComboBox { Location = new Point(350, 58), Size = new Size(125, 27), DropDownStyle = ComboBoxStyle.DropDownList };
        cmbVisitType.Items.AddRange(new object[] { "WALKIN", "APPOINTMENT", "RETURN" });
        cmbVisitType.SelectedIndex = 0;

        var lblRoom = new Label { Location = new Point(485, 62), Size = new Size(55, 24), Text = "Phòng:" };
        cmbRoom = new ComboBox { Location = new Point(540, 58), Size = new Size(65, 27), DropDownStyle = ComboBoxStyle.DropDownList };
        cmbRoom.Items.AddRange(new object[] { 1, 2, 3, 4 });
        cmbRoom.SelectedIndex = 0;

        btnRegister = new Button { Location = new Point(615, 57), Size = new Size(95, 29), Text = "D2: Đăng ký" };
        btnCallNext = new Button { Location = new Point(716, 57), Size = new Size(95, 29), Text = "D3: Gọi số" };
        btnBatchDemo = new Button { Location = new Point(817, 57), Size = new Size(141, 29), Text = "D5: Demo x10" };

        btnRouteD4 = new Button { Location = new Point(16, 94), Size = new Size(145, 28), Text = "D4: Điều hướng" };
        btnOpenRoomD6 = new Button { Location = new Point(169, 94), Size = new Size(165, 28), Text = "D6: Phòng & Ảnh" };
        btnPharmacyD7 = new Button { Location = new Point(342, 94), Size = new Size(145, 28), Text = "D7: Quầy thuốc" };
        btnSummaryD7 = new Button { Location = new Point(495, 94), Size = new Size(165, 28), Text = "D7: Tổng hợp" };

        dgvQueue = new DataGridView
        {
            Location = new Point(16, 132),
            Size = new Size(942, 230),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };

        txtLog = new RichTextBox { Location = new Point(16, 374), Size = new Size(942, 160), ReadOnly = true };

        btnConnect.Click += btnConnect_Click;
        btnRegister.Click += btnRegister_Click;
        btnCallNext.Click += btnCallNext_Click;
        btnBatchDemo.Click += btnBatchDemo_Click;
        btnRouteD4.Click += btnRouteD4_Click;
        btnOpenRoomD6.Click += btnOpenRoomD6_Click;
        btnPharmacyD7.Click += btnPharmacyD7_Click;
        btnSummaryD7.Click += btnSummaryD7_Click;

        ClientSize = new Size(974, 550);
        Text = "Quầy nhận bệnh - NT106 (D1-D7)";
        Controls.AddRange(new Control[]
        {
            txtHost, txtPort, btnConnect, lblStatus, lblCurrentTicket,
            lblName, txtPatientName, lblType, cmbVisitType, lblRoom, cmbRoom,
            btnRegister, btnCallNext, btnBatchDemo,
            btnRouteD4, btnOpenRoomD6, btnPharmacyD7, btnSummaryD7,
            dgvQueue, txtLog
        });
    }

    private TextBox txtHost;
    private TextBox txtPort;
    private Button btnConnect;
    private Label lblStatus;
    private Label lblCurrentTicket;
    private TextBox txtPatientName;
    private ComboBox cmbVisitType;
    private ComboBox cmbRoom;
    private Button btnRegister;
    private Button btnCallNext;
    private Button btnBatchDemo;
    private Button btnRouteD4;
    private Button btnOpenRoomD6;
    private Button btnPharmacyD7;
    private Button btnSummaryD7;
    private DataGridView dgvQueue;
    private RichTextBox txtLog;
}
