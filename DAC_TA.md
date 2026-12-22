# Đặc tả luật xếp hàng (nộp giảng viên)

## Cấp số
- Người có hẹn: H001, H002... Người vãng lai: V001, V002... (đánh lại mỗi ngày).
- Chỉ được tính là "có hẹn" khi đến trong khoảng ±30 phút so với giờ hẹn, ngoài khoảng đó xếp như vãng lai.

## Ba nhóm trong mỗi phòng khám (1, 2, 3)
- H: có hẹn, chưa được phòng nào phục vụ trong lượt khám này.
- R: quay lại / chuyển phòng (đã được ít nhất một phòng phục vụ).
- V: vãng lai, chưa được phòng nào phục vụ.

Trong một nhóm: ai vào hàng trước được gọi trước.

## Vòng gọi: H → R → H → V → (lặp lại)
Mỗi lần bác sĩ bấm "Gọi số tiếp", máy chủ gọi người đầu của nhóm tới lượt. Nhóm tới lượt đang trống
thì bỏ qua, chuyển sang lượt kế. Vị trí vòng được lưu trong CSDL, riêng cho từng phòng.
Quầy thuốc: gọi theo thứ tự đến (nhân viên chọn).

## Cam kết
| Người đứng thứ k trong nhóm | Được gọi trong tối đa |
|---|---|
| H (có hẹn) | 2k lượt gọi của phòng đó |
| R (quay lại) | 4k lượt gọi |
| V (vãng lai) | 4k lượt gọi |

## Chứng minh
1. Vòng có 4 ô: H chiếm 2 ô cách đều (ô 1, ô 3), R một ô, V một ô.
2. Con trỏ vòng chỉ tiến tới, và chỉ bỏ qua ô của nhóm đang trống. Nhóm đang có người chờ
   không bao giờ bị bỏ qua.
3. Vậy giữa hai lần phục vụ liên tiếp của nhóm R (hoặc V) có nhiều nhất 3 lượt của nhóm khác;
   với H nhiều nhất 1 lượt.
4. Trong nhóm là FIFO, người đến sau không chen lên trước. Nên người thứ k được gọi sau tối đa
   4k lượt (H: 2k), bất kể có thêm bao nhiêu người mới đến hay quay lại. Do đó không ai bị bỏ đói.

Ví dụ: hai người vãng lai đứng đầu nhóm V, dù có 10 hay 100 người có hẹn, được gọi trong 4 và 8 lượt.

## Người đo thính lực xong quay lại phòng 1
Vào cuối nhóm R, không phải cuối cả hàng: nếu đứng đầu nhóm R thì được gọi trong tối đa 4 lượt.
Cũng không lên đầu hàng: người mới vẫn giữ nguyên các ô H và V của mình.

Cột "Thứ tự chờ" là thứ tự dự kiến theo tình trạng hiện tại. Nó có thể đổi khi một nhóm đang trống
có người mới vào, nhưng không bao giờ vượt cam kết ở bảng trên.

## Chỉ định
- Toa gần nhất còn chỉ định chưa làm: vào thẳng phòng 2 hoặc 3 (cả hai: phòng 2 → phòng 3 → phòng 1).
- Mỗi lượt khám, đo thính lực và nội soi mỗi loại chỉ một lần; chỉ định lần hai bị từ chối.
