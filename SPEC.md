# Đặc tả luật xếp hàng Phòng 1 (ClinicApp)

1. **Hẹn trước vs Vãng lai (D1):** Tỷ lệ cố định **2 Hẹn : 1 Vãng lai** (lưu `appt_streak` trong bảng `AppState` của SQLite).
   - Nếu `appt_streak < 2` và còn người hẹn -> gọi người hẹn, tăng `appt_streak`.
   - Ngược lại -> gọi người vãng lai, đặt `appt_streak = 0`.
   - **Cam kết chống bỏ đói:** Mỗi người vãng lai đứng đầu hàng chờ tối đa **2 lượt hẹn** mỗi chu kỳ. Xen kẽ `H1, V1, H2, V2, H3, V3` -> gọi đúng `H1, H2, V1, H3, V2, V3`. Với 10 người hẹn + 2 vãng lai chờ -> `V1` ở lượt thứ **3**, `V2` ở lượt thứ **6**.

2. **Quay lại P1 vs Bệnh nhân mới (D2):** Tỷ lệ xen kẽ **1 Quay lại : 1 Mới** (lưu `last_was_return` trong SQLite, ưu tiên người quay lại trước khi hòa).
   - **Cam kết công bằng:** Người quay lại chờ tối đa **1 lượt mới**; người mới đứng đầu hàng bị chèn tối đa **1 lượt quay lại** dù dòng quay lại liên tục 3 phút (người mới thứ 2 chờ tối đa **3 lượt**: 1 quay lại, người mới 1, 1 quay lại).
