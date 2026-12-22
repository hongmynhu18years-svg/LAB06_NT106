using System.Net.Sockets;
using System.Security.Cryptography;
using Clinic.Shared;

namespace Lab06;

public partial class Client
{
    string? SelectedTicket => (grid.CurrentRow?.DataBoundItem as PatientDto)?.Ticket;

    // Mỗi yêu cầu dùng một kết nối riêng nên không chặn việc gọi số
    async Task<(FileMsg Msg, byte[] Data)> FileRequestAsync(FileMsg request, byte[]? data = null)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(ipBox.Text.Trim(), 5001).WaitAsync(TimeSpan.FromSeconds(3));
        var s = tcp.GetStream();
        await FileFrame.WriteAsync(s, request, data).WaitAsync(TimeSpan.FromSeconds(60));
        var reply = await FileFrame.ReadAsync(s).WaitAsync(TimeSpan.FromSeconds(60));
        if (reply.Msg.Error != null) throw new InvalidOperationException(reply.Msg.Error);
        return reply;
    }

    async Task UploadFiles()
    {
        var ticket = SelectedTicket;
        if (ticket == null) return;
        using var dialog = new OpenFileDialog
        { Multiselect = true, Filter = "Ảnh|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var files = dialog.FileNames;
        var description = "";
        using (var box = new Form { Text = "Mô tả kết quả", Width = 420, Height = 160 })
        {
            var text = new TextBox { Dock = DockStyle.Top };
            var ok = new Button { Text = "Tải lên", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
            box.Controls.Add(text);
            box.Controls.Add(ok);
            box.AcceptButton = ok;
            if (box.ShowDialog(this) != DialogResult.OK) return;
            description = text.Text;
        }
        try
        {
            foreach (var file in files)
            {
                var data = await File.ReadAllBytesAsync(file);
                if (data.Length > FileFrame.MaxFile)
                    throw new InvalidOperationException("Tệp lớn hơn 20 MB");
                status.Text = "Đang tải " + Path.GetFileName(file);
                await FileRequestAsync(new FileMsg("upload", ticket, FileName: Path.GetFileName(file),
                    Description: description, Size: data.Length,
                    Sha256: Convert.ToHexString(SHA256.HashData(data))), data);
            }
            status.Text = $"Đã tải {files.Length} tệp cho {ticket}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Tải lên thất bại"); }
    }

    async Task ShowHistory()
    {
        var ticket = SelectedTicket;
        if (ticket == null) return;
        try
        {
            var reply = await FileRequestAsync(new FileMsg("history", ticket));
            var window = new Form { Text = $"Lịch sử của {ticket} (bấm đúp để xem ảnh)", Width = 800, Height = 400 };
            var list = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                DataSource = reply.Msg.Items
            };
            list.CellDoubleClick += async (s, e) =>
            {
                if (e.RowIndex >= 0 && list.Rows[e.RowIndex].DataBoundItem is FileItem item)
                    await ShowImage(item);
            };
            window.Controls.Add(list);
            window.Show(this);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Không xem được lịch sử"); }
    }

    async Task ShowImage(FileItem item)
    {
        try
        {
            var (msg, data) = await FileRequestAsync(new FileMsg("download", Id: item.Id));
            if (Convert.ToHexString(SHA256.HashData(data)) != msg.Sha256)
                throw new InvalidDataException("Ảnh tải về không nguyên vẹn");
            var window = new Form { Text = $"{item.Loai} {item.ThoiGian}: {item.TenTep}", Width = 800, Height = 600 };
            window.Controls.Add(new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = Image.FromStream(new MemoryStream(data))
            });
            window.Show(this);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Không mở được ảnh"); }
    }
}
