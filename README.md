# ClinicQueue NT106 (.NET 11) - Thực hành Lập trình mạng

Đã cấu hình sẵn cho **.NET 11 SDK** (`net11.0` và `net11.0-windows`) để mở trực tiếp trên Visual Studio 2026.

## Cấu trúc solution
- `Database/Database.sql`: Schema SQL Server, bảng Idempotency, View D7.
- `ClinicServer/`: TCP Server, framing, quản lý 5 client, thuật toán hàng chờ (WRR + Aging), SQL Repositories.
- `ClinicClient/`: WinForms App gồm ReceptionForm, RoomForm, PharmacyForm, MedicalHistoryForm.

## Cách chạy nhanh
1. Chạy `Database/Database.sql` trên SQL Server (nếu cần test DB).
2. Mở `ClinicQueue_NT106.sln` trong Visual Studio 2026.
3. Chạy `ClinicServer` trước (cổng 9000).
4. Chạy `ClinicClient` (chuột phải `ClinicClient` -> Debug -> Start new instance để mở nhiều quầy/phòng).
