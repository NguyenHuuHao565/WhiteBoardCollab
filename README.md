# Bảng Trắng Cộng Tác Thời Gian Thực (Collaborative Whiteboard)

Đồ án môn **Lập trình mạng** — Khoa Công nghệ Thông tin, Trường Đại học Công Thương TP. HCM (HUIT).

* **Giảng viên hướng dẫn:** Trần Vũ Đại
* **Nhóm sinh viên thực hiện:**
  1. `2001230331` — Trần Bảo Hưng *(Nhóm trưởng)*
  2. `2001230215` — Nguyễn Hữu Hảo
  3. `2033230232` — Nguyễn Thiện Phúc
  4. `2033240261` — Đặng Hoàng Phúc

---

## 1. Công nghệ & Kiến trúc

* **Ngôn ngữ / Nền tảng:** C# 13, **.NET 9** (`net9.0` và `net9.0-windows`)
* **Mạng:** `System.Net.Sockets` — kết hợp **TCP (cổng 5000, `NoDelay = true`)** cho lệnh điều khiển, chốt nét, phân quyền, snapshot và **UDP (cổng 5001, datagram ≤ 1200 byte)** cho điểm vẽ tức thời và vị trí con trỏ.
* **Đồ họa Client:** Windows Forms + **GDI+** (`System.Drawing`, hệ tọa độ logic `1920 × 1080`, `DoubleBuffered`, Bitmap đệm nét đã chốt, `SmoothingMode.AntiAlias`, vẽ lại theo vùng `Invalidate(Rectangle)`).
* **Tối ưu & Đồng bộ:**
  * Phần đầu gói tin cố định 8 byte (`PacketHeader`), tuần tự hóa nhị phân Little-Endian.
  * Nén tọa độ **Delta + ZigZag + Varint (LEB128)**, lọc điểm `< 2 px`, Ramer–Douglas–Peucker.
  * Nén **Deflate** cho `ROOM_STATE`, `LOAD_BOARD` và tệp `.wbd`.
  * Chia mảnh tự động (`PacketFlags.Fragmented` / `LastFragment`) cho gói TCP vượt 32 KB (hỗ trợ snapshot > 65.535 byte).
  * Authoritative server gán `Sequence` toàn cục, hàng đợi gửi riêng `Channel` cho từng client, so sánh quay vòng 16-bit RFC 1982 cho gói UDP.

---

## 2. Cấu trúc Solution (`WhiteboardSolution.sln`)

```text
WhiteboardSolution.sln
├── WhiteboardShared/        # Class Library (.NET 9): PacketHeader, Enums, Models, CoordinateCodec, Deflate, Framing, Fragmenter, .wbd
├── WhiteboardServer/        # Console App (.NET 9): TCP 5000, UDP 5001, RoomManager, Broadcaster, Heartbeat, ServerMetrics
├── WhiteboardClient/        # WinForms App (.NET 9-windows): ConnectForm, MainForm, WhiteboardCanvas, ColorPalettePanel, MemberListPanel
├── WhiteboardBenchmark/     # Console App (.NET 9): Đo đạc nén tọa độ, chia mảnh > 65 KB và giả lập tải 50 client
└── WhiteboardShared.Tests/  # xUnit Test (.NET 9): 29 unit test kiểm thử mã hóa, phân khung TCP, chia mảnh, RFC 1982, .wbd
```

---

## 3. Hướng dẫn biên dịch, kiểm thử và chạy

Yêu cầu cài đặt **.NET SDK 9.0** (hoặc .NET 10 SDK có runtime .NET 9) trên Windows 10/11.

### Biên dịch toàn bộ solution
```powershell
dotnet build WhiteboardSolution.sln
```

### Chạy Unit Test (xUnit)
```powershell
dotnet test WhiteboardSolution.sln --no-build
```

### Khởi động Máy chủ (`WhiteboardServer`)
```powershell
dotnet run --project WhiteboardServer/WhiteboardServer.csproj
```
* Tùy chọn tham số: `--tcp <port> --udp <port> --daemon`
* Lệnh tương tác trên Console máy chủ: `stats` (thống kê kết nối & băng thông), `rooms` (danh sách phòng), `chaos <loss%> <delayMs>` / `chaos off` (giả lập rớt gói & trễ UDP), `quit` (dừng máy chủ).
* Máy chủ tự động lắng nghe UDP Broadcast cổng `5002` để hỗ trợ nút **Quét LAN** từ Client.
* Nhật ký hoạt động được ghi tự động vào `server.log`.

### Khởi động Ứng dụng Client (`WhiteboardClient`)
```powershell
dotnet run --project WhiteboardClient/WhiteboardClient.csproj
```
Có thể mở nhiều cửa sổ đồng thời (1 Giáo viên tạo phòng, nhiều Học sinh nhập mã phòng 6 ký tự để tham gia).

### Chạy công cụ đo đạc & giả lập 50 client (`WhiteboardBenchmark`)
*(Khởi động `WhiteboardServer` trước ở một terminal khác)*
```powershell
dotnet run --project WhiteboardBenchmark/WhiteboardBenchmark.csproj -- --clients 50 --duration 5
```
Nếu chỉ muốn chạy kiểm thử nén tọa độ & chia mảnh offline:
```powershell
dotnet run --project WhiteboardBenchmark/WhiteboardBenchmark.csproj -- --offline-only
```

---

## 4. Tính năng chính & Phím tắt

### Chức năng theo vai trò
* **Chung (Giáo viên & Học sinh):** Quét tìm máy chủ LAN bằng UDP Broadcast (cổng 5002), kết nối máy chủ, Bút, Tẩy, Đường thẳng, Hình chữ nhật, Ellipse, Bảng 12 màu + chọn màu tùy chỉnh, Cỡ nét 1–50 px, Hoàn tác/Làm lại nét của chính mình, Xem nét vẽ & con trỏ kèm tên thời gian thực, Danh sách thành viên, Khung **Trò chuyện lớp học** thời gian thực, Cửa sổ **Mạng** giám sát gói tin TCP/UDP & % tiết kiệm băng thông trực tiếp, Xuất ảnh PNG (`1920 × 1080`), Tự động kết nối lại tối đa 5 lần khi đứt mạng tạm thời.
* **Riêng Giáo viên:** Tạo phòng (mã 6 ký tự), Khóa/Mở quyền vẽ cả lớp, Cấp/Thu hồi quyền vẽ từng học sinh, Xóa toàn bộ bảng, Mời thành viên rời phòng (Kick), Lưu/Mở tệp bảng vẽ `.wbd`.
* **Riêng Học sinh:** Tham gia phòng bằng mã, Giơ tay xin quyền vẽ (`✋`).

### Phím tắt trên bảng vẽ
| Phím tắt | Chức năng |
|---|---|
| `P` | Chọn công cụ **Bút** |
| `E` | Chọn công cụ **Tẩy** |
| `L` | Chọn công cụ **Đường thẳng** |
| `R` | Chọn công cụ **Hình chữ nhật** |
| `O` | Chọn công cụ **Ellipse** |
| `Ctrl + Z` | **Hoàn tác** nét gần nhất của bản thân |
| `Ctrl + Y` | **Làm lại** nét vừa hoàn tác |
| `Ctrl + S` | **Lưu `.wbd`** (Giáo viên) hoặc **Xuất PNG** (Học sinh) |
| Lăn chuột | Tăng/giảm độ dày nét (1–50 px) |

---

## 5. Kết quả kiểm thử đã xác thực

* **Unit Test (`WhiteboardShared.Tests`):** `29/29` test **PASS** (Delta+ZigZag+Varint khớp Hình 2.9, Bảng 2.9, Bảng 2.10; framing TCP chia mảnh nhỏ; ghép mảnh 110.000 byte; RFC 1982 quay vòng 16-bit; `.wbd` round-trip).
* **Nén tọa độ (so với JSON):**
  * 50 điểm: `951 B` → `103 B` (**2,06 B/điểm**, bằng **10,8%** JSON)
  * 200 điểm: `3.601 B` → `404 B` (**2,02 B/điểm**, bằng **11,2%** JSON)
  * 1.000 điểm: `17.585 B` → `2.004 B` (**2,00 B/điểm**, bằng **11,4%** JSON)
* **Tải thực tế 50 client đồng thời (`127.0.0.1:5000`, 5 giây):**
  * Kết nối thành công: **50/50 client**.
  * Nạp `LOAD_BOARD` nén `76.747 byte` (320 nét) + vẽ mới `1.150 nét` → **1.470 nét** đồng bộ **nhất quán 100%** `Sequence` trên tất cả 50 client (**PASS**).
  * Độ trễ RTT (`PING/PONG`): **Min 0,60 ms | Avg 5,49 ms | P95 10,87 ms | Max 30,82 ms** (đạt mục tiêu `< 100 ms`).
