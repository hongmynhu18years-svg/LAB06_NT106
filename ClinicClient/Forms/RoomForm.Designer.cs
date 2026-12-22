namespace ClinicClient.Forms;

partial class RoomForm
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null)) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        lblRoomTitle = new Label { Location = new Point(16, 14), Size = new Size(420, 32), Text = "Phòng khám", Font = new Font("Segoe UI", 14F, FontStyle.Bold) };
        lblServing = new Label { Location = new Point(450, 16), Size = new Size(340, 28), Text = "Số đang khám: --", Font = new Font("Segoe UI", 11F, FontStyle.Bold) };

        btnCallNext = new Button { Location = new Point(16, 58), Size = new Size(140, 34), Text = "Gọi số tiếp theo" };
        btnComplete = new Button { Location = new Point(166, 58), Size = new Size(150, 34), Text = "Hoàn thành khám" };
        btnHistory = new Button { Location = new Point(326, 58), Size = new Size(150, 34), Text = "Lịch sử & Toa cũ" };

        chkAudio = new CheckBox { Location = new Point(16, 106), Size = new Size(150, 24), Text = "Chỉ định thính lực" };
        chkEndoscopy = new CheckBox { Location = new Point(176, 106), Size = new Size(150, 24), Text = "Chỉ định nội soi" };
        txtOrderCode = new TextBox { Location = new Point(336, 104), Size = new Size(180, 27), PlaceholderText = "Mã XN (VD: AUDIO_TEST)" };

        txtNotes = new TextBox { Location = new Point(16, 142), Size = new Size(500, 140), Multiline = true, PlaceholderText = "Nhập kết quả khám / chẩn đoán..." };

        btnPickImage = new Button { Location = new Point(16, 294), Size = new Size(130, 32), Text = "Chọn ảnh..." };
        btnUploadImage = new Button { Location = new Point(156, 294), Size = new Size(150, 32), Text = "Upload ảnh (SHA-256)" };
        progressBar1 = new ProgressBar { Location = new Point(316, 298), Size = new Size(200, 24) };
        lblHash = new Label { Location = new Point(16, 336), Size = new Size(500, 44), Text = "SHA-256: chưa có" };

        picPreview = new PictureBox
        {
            Location = new Point(534, 58),
            Size = new Size(340, 320),
            BorderStyle = BorderStyle.FixedSingle,
            SizeMode = PictureBoxSizeMode.Zoom
        };

        btnCallNext.Click += btnCallNext_Click;
        btnComplete.Click += btnComplete_Click;
        btnHistory.Click += btnHistory_Click;
        btnPickImage.Click += btnPickImage_Click;
        btnUploadImage.Click += btnUploadImage_Click;

        ClientSize = new Size(894, 400);
        Text = "RoomForm - NT106";
        Controls.AddRange(new Control[]
        {
            lblRoomTitle, lblServing, btnCallNext, btnComplete, btnHistory,
            chkAudio, chkEndoscopy, txtOrderCode, txtNotes,
            btnPickImage, btnUploadImage, progressBar1, lblHash, picPreview
        });
    }

    private Label lblRoomTitle;
    private Label lblServing;
    private Button btnCallNext;
    private Button btnComplete;
    private Button btnHistory;
    private CheckBox chkAudio;
    private CheckBox chkEndoscopy;
    private TextBox txtOrderCode;
    private TextBox txtNotes;
    private Button btnPickImage;
    private Button btnUploadImage;
    private ProgressBar progressBar1;
    private Label lblHash;
    private PictureBox picPreview;
}
