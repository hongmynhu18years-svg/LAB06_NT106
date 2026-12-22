namespace ClinicClient.Forms;

partial class PharmacyForm
{
    private System.ComponentModel.IContainer components = null;
    private Label lblTitle;
    private DataGridView dgvQueue;
    private Button btnDispense;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null)) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        lblTitle = new Label { Location = new Point(16, 16), Size = new Size(400, 30), Text = "Phòng 4 - Quầy thuốc", Font = new Font("Segoe UI", 13F, FontStyle.Bold) };
        dgvQueue = new DataGridView
        {
            Location = new Point(16, 56),
            Size = new Size(720, 280),
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        btnDispense = new Button { Location = new Point(16, 350), Size = new Size(160, 34), Text = "Cấp thuốc & Hoàn tất" };
        btnDispense.Click += btnDispense_Click;

        ClientSize = new Size(752, 400);
        Text = "PharmacyForm - NT106";
        Controls.AddRange(new Control[] { lblTitle, dgvQueue, btnDispense });
    }
}
