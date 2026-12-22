namespace ClinicClient.Forms;

partial class MedicalHistoryForm
{
    private System.ComponentModel.IContainer components = null;
    private TextBox txtPatientId;
    private Button btnSearch;
    private DataGridView dgvHistory;
    private DataGridView dgvPrescriptions;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null)) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        txtPatientId = new TextBox { Location = new Point(16, 16), Size = new Size(160, 27), PlaceholderText = "PatientId (VD: 1)" };
        btnSearch = new Button { Location = new Point(186, 15), Size = new Size(110, 29), Text = "Tra cứu" };

        dgvHistory = new DataGridView
        {
            Location = new Point(16, 56),
            Size = new Size(760, 190),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };

        dgvPrescriptions = new DataGridView
        {
            Location = new Point(16, 260),
            Size = new Size(760, 170),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };

        btnSearch.Click += btnSearch_Click;

        ClientSize = new Size(792, 446);
        Text = "Lịch sử khám & Toa thuốc cũ";
        Controls.AddRange(new Control[] { txtPatientId, btnSearch, dgvHistory, dgvPrescriptions });
    }
}
