# Phòng khám tai mũi họng (đề B)

## Cài đặt
Mỗi máy cài **.NET 10 SDK**. Máy chủ lần đầu cần Internet để tải gói SQLite.
Máy khách chạy trên Windows.

## Chạy
Máy chủ (mở cổng 5000 trong Windows Firewall, xem IP bằng `ipconfig`):

    cd Server
    dotnet run

Máy khách (mỗi cửa sổ một lần chạy), nhập IP máy chủ và chọn vai trò:

    cd Client
    dotnet run

Dữ liệu nằm ở `Server/data` (CSDL `phongkham.db` và thư mục `files`).
Muốn làm lại từ đầu: tắt máy chủ, xóa thư mục `data`. Nên làm vậy trước D1 để vòng gọi bắt đầu từ H.

## Thao tác chính
- **Quầy nhận bệnh:** Lưu hồ sơ mới, Cập nhật hồ sơ đã chọn (tìm trước), Đăng ký cấp số; lọc danh sách theo phòng.
- **Phòng 1:** Lưu kết quả khám, Lưu toa thuốc, Đã khám xong (cần có toa), chỉ định đo thính lực / nội soi.
- **Phòng 2, 3:** tải kết quả, đánh dấu đã đo thính lực / đã nội soi.

## Cấu trúc
| Tệp | Nội dung |
|---|---|
| Shared/Net.cs | Đóng khung gói tin trên TCP |
| Server/Program.cs | Nhận kết nối, lệnh console |
| Server/Clinic.cs | Luật xếp hàng, nghiệp vụ, CSDL |
| Client/BaseForm.cs | Gửi lệnh, tự cập nhật mỗi giây |
| Client/*Form.cs | Màn hình các vai trò |

## Ý chính để trả lời giảng viên
- **Đóng khung:** `[4 byte độ dài][JSON][8 byte độ dài][tệp]`, đọc bằng `ReadExactlyAsync` vì TCP không giữ ranh giới gói.
- **Tự nối lại:** mỗi yêu cầu là một kết nối mới, danh sách cập nhật mỗi giây.
- **Đúng một lần:** mỗi yêu cầu có `ReqId`; kết quả được lưu cùng giao dịch với dữ liệu, gửi lại thì trả kết quả cũ.
- **Tắt cứng:** mọi trạng thái, thứ tự, vị trí vòng gọi đều nằm trong SQLite.
- **Ảnh nặng không làm đứng màn hình:** máy khách dùng `async`, máy chủ xử lý mỗi kết nối trên một task.

## Gợi ý khi demo
- D4: tắt `Server` trong Task Manager, rồi `dotnet run` lại.
- D5: gõ `cham 3000` ở cửa sổ máy chủ (trễ phản hồi 3 giây) để kịp rút mạng trước khi xác nhận về;
  đừng sửa ô nhập giữa các lần bấm. Gõ `cham 0` để tắt. Gõ `dem` trước và sau để đếm.
- D6: `certutil -hashfile <tệp> SHA256` trên tệp gốc và tệp trong `Server/data/files`.
- D7: gõ `tongket` ở cửa sổ máy chủ. Bệnh nhân còn ở phòng chờ vẫn có đường đi tiếp.
- D3: dữ liệu mẫu có "Trần Thị Bình, 1990, 0900000001" (còn chỉ định nội soi)
  và "Lê Văn Cường, 1985, 0900000002" (không có). Tìm ở quầy rồi bấm Đăng ký.

## Git
Đề yêu cầu có commit của cả năm người, nên mỗi người tự commit phần mình bằng tài khoản của mình.
Gợi ý chia: (1) Shared + Server/Program, (2) Clinic: tiếp nhận + hàng chờ,
(3) Clinic: khám, toa, tệp, (4) Client: khung + tiếp nhận + thuốc, (5) Client: phòng 1–3.
