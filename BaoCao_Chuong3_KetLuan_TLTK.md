# CHƯƠNG 3: CÀI ĐẶT CHƯƠNG TRÌNH

Chương này trình bày chi tiết quá trình hiện thực hóa hệ thống **Bảng trắng cộng tác thời gian thực (Collaborative Whiteboard)** dựa trên kiến trúc, cấu trúc dữ liệu, giao thức nhị phân và cơ chế đồng bộ hóa đã đặc tả ở Chương 1 và Chương 2. Nội dung gồm các phần: (1) tổ chức mã nguồn và các bổ sung kỹ thuật khi cài đặt; (2) thiết kế giao diện người dùng (Windows Forms + GDI+) và giao diện quản trị máy chủ; (3) thiết kế chức năng của từng phân hệ (`WhiteboardShared`, `WhiteboardServer`, `WhiteboardClient`); và (4) kiểm thử đơn vị, kiểm thử tải 50 client cùng số liệu đo đạc băng thông, độ trễ thực tế.

---

## 3.1. TỔ CHỨC MÃ NGUỒN VÀ CÁC BỔ SUNG KỸ THUẬT KHI CÀI ĐẶT

### 3.1.1. Tổ chức Solution và các Project

Solution `WhiteboardSolution.sln` được phát triển bằng ngôn ngữ **C# 13** trên nền tảng **.NET 9**, tổ chức thành 5 project như sau:

1. **`WhiteboardShared`** *(Class Library – `net9.0`)*: Thư viện dùng chung giữa máy chủ và client, chứa hằng số giao thức, kiểu liệt kê, mô hình dữ liệu (`Stroke`, `StrokePoint`, `PacketHeader`, `RoomStateDto`, `ParticipantInfo`), bộ nén tọa độ (`CoordinateCodec`), nén `DeflateHelper`, phân khung TCP (`PacketFraming`), chia/ghép mảnh (`PacketFragmenter`, `PacketReassembler`), tuần tự hóa nhị phân (`PacketSerializer`) và định dạng tệp `.wbd` (`WbdFileFormat`).
2. **`WhiteboardServer`** *(Console App – `net9.0`)*: Ứng dụng máy chủ lắng nghe đồng thời TCP cổng `5000` và UDP cổng `5001`, quản lý nhiều phòng học, phân quyền, phát quảng bá qua `System.Threading.Channels`, phát hiện mất kết nối bằng heartbeat và thống kê lưu lượng mạng.
3. **`WhiteboardClient`** *(Windows Forms App – `net9.0-windows`)*: Ứng dụng giao diện đồ họa người dùng trên Windows, tích hợp bảng vẽ GDI+ (`WhiteboardCanvas`), quản lý luồng mạng nền tách khỏi luồng UI (`NetworkClient`, `IncomingEventQueue`), gom điểm (`StrokeBatcher`) và tự động kết nối lại.
4. **`WhiteboardBenchmark`** *(Console App – `net9.0`)*: Công cụ kiểm thử hiệu năng nén tọa độ (so với JSON) và giả lập tải 50 client đồng thời để đo độ trễ RTT, lưu lượng và tính nhất quán trạng thái.
5. **`WhiteboardShared.Tests`** *(xUnit Test Project – `net9.0`)*: Bộ kiểm thử đơn vị tự động cho bộ mã hóa tọa độ, phân khung TCP, chia/ghép mảnh gói tin, so sánh số thứ tự quay vòng và tệp `.wbd`.

```text
WhiteboardSolution.sln
├── WhiteboardShared/
│   ├── Constants/ProtocolConstants.cs
│   ├── Enums/ (Role, ToolType, MessageType, PacketFlags, ErrorCode)
│   ├── Models/ (StrokePoint, Stroke, ParticipantInfo, RoomStateDto, PacketHeader, Payloads)
│   ├── Compression/ (CoordinateCodec, DeflateHelper)
│   └── Protocol/ (SequenceHelper, PacketFraming, PacketFragmenter, PacketSerializer, WbdFileFormat)
├── WhiteboardServer/
│   ├── Core/ (WhiteboardServerHost, ClientSession, Room, RoomManager)
│   ├── Networking/ (TcpSessionHandler, UdpPacketHandler, MessageDispatcher, Broadcaster)
│   ├── Monitoring/ServerMetrics.cs
│   └── Program.cs
├── WhiteboardClient/
│   ├── Networking/ (NetworkClient, IncomingEventQueue)
│   ├── State/ (BoardState, StrokeBatcher)
│   ├── Controls/ (WhiteboardCanvas, ColorPalettePanel, MemberListPanel)
│   ├── Forms/ (ConnectForm, MainForm)
│   └── Program.cs
├── WhiteboardBenchmark/Program.cs
└── WhiteboardShared.Tests/
    ├── CoordinateCodecTests.cs
    ├── PacketFramingAndFragmentationTests.cs
    └── PacketSerializerAndWbdTests.cs
```

### 3.1.2. Các hiệu chỉnh và bổ sung kỹ thuật so với thiết kế ban đầu

Trong quá trình triển khai mã nguồn từ đặc tả Chương 1, nhóm phát hiện và xử lý các điểm kỹ thuật sau nhằm bảo đảm giao thức vận hành khép kín, không phát sinh lỗi biên:

1. **Cơ chế chia mảnh cho gói TCP vượt 65.535 byte (`PacketFlags.Fragmented`, `LastFragment`):**
   * Vì trường `PayloadLength` trong `PacketHeader` dài 2 byte (tối đa 65.535 byte), một ảnh chụp phòng `ROOM_STATE`, gói nạp bảng `LOAD_BOARD` hoặc nét vẽ tự do quá dài có thể vượt ngưỡng này.
   * Thay vì mở rộng kích thước header (làm tăng chi phí băng thông cho mọi gói nhỏ), nhóm tận dụng hai bit dự phòng trong `PacketFlags` (Bảng 1.12): `Fragmented = 4` (bit 2) và `LastFragment = 8` (bit 3). Mọi payload TCP vượt `32.768` byte được cắt thành các mảnh ≤ 32 KB; bên nhận dùng `PacketReassembler` ghép theo thứ tự TCP đến khi gặp `LastFragment` rồi mới giải nén Deflate và giải mã.
2. **Thông điệp đăng ký kênh UDP (`UDP_REGISTER = 0x09`) và nạp bảng (`LOAD_BOARD = 0x16`):**
   * Để máy chủ ghi nhận được `IPEndPoint` của client mới vào phòng ngay cả khi người đó chưa vẽ hay di chuột, client gửi gói `UDP_REGISTER` kèm `SessionToken` qua UDP ngay sau khi nhận `WELCOME` (gửi lặp tối đa 4 lần cách nhau 150 ms đến khi nhận gói ACK từ máy chủ).
   * Bổ sung `LOAD_BOARD (0x16)` cho UC17 (Giáo viên mở tệp `.wbd`): client gửi danh sách nét nén Deflate (hỗ trợ chia mảnh), máy chủ kiểm tra quyền chủ phòng, thay thế lịch sử phòng, cấp lại `Sequence` và phát `ROOM_STATE` mới cho tất cả thành viên.
3. **Phản hồi cho `CREATE_ROOM` và tính năng công cụ Tẩy (`Eraser`):**
   * Sau khi nhận `CREATE_ROOM (0x03)` từ giáo viên, máy chủ phản hồi trực tiếp bằng `ROOM_STATE (0x05)` chứa mã phòng 6 ký tự mới sinh, thống nhất luồng xử lý giao diện với `JOIN_ROOM`.
   * Công cụ Tẩy (`ToolType.Eraser`) được cài đặt thống nhất dưới dạng nét vẽ màu nền trắng theo đúng thứ tự `Sequence` toàn cục (mục 2.7.2), bảo đảm tính năng Undo/Redo (UC08) hoạt động chính xác cho cả nét vẽ và nét tẩy.
4. **Chuẩn hóa địa chỉ IPv4-mapped IPv6 trên `.NET 9`:**
   * Khi client kết nối bằng `TcpClient` dual-stack trên Windows, địa chỉ đầu xa có thể ở dạng `::ffff:127.0.0.1`. Nhóm xử lý ánh xạ `MapToIPv4()` trước khi khởi tạo `UdpClient(0, remoteIp.AddressFamily)` để tránh lỗi `SocketException (10047)` khi gửi gói UDP.
5. **Ghi chú hiệu đính văn bản Chương 1:**
   * Đồng bộ tên project dùng chung trong Bảng 1.2 từ `Whiteboard.Shared` thành `WhiteboardShared`; chỉnh sửa câu mở đầu mục 1.2 từ *"ba thành viên"* thành *"bốn thành viên"* và bổ sung `SV4` vào ghi chú Bảng 1.17 cho khớp với trang bìa và bảng phân công.

---

## 3.2. THIẾT KẾ GIAO DIỆN

### 3.2.1. Nguyên tắc thiết kế giao diện Client

Giao diện `WhiteboardClient` được xây dựng bằng Windows Forms trên `.NET 9`, sử dụng phông chữ `Segoe UI` thân thiện tiếng Việt, hỗ trợ High-DPI và bố cục co giãn tự động (`Dock` / `FlowLayoutPanel`). Bảng màu chủ đạo sử dụng nền xám nhạt (`#F1F5F9`), thanh công cụ trắng (`#FFFFFF`) kết hợp màu nhấn chàm (`#4F46E5`) cho công cụ đang kích hoạt, màu xanh lá (`#16A34A`) cho trạng thái được phép vẽ và màu hổ phách (`#D97706`) cho cảnh báo hoặc trạng thái giơ tay.

### 3.2.2. Màn hình kết nối và tạo/tham gia phòng (`ConnectForm`)

`ConnectForm` (`480 × 500`, cố định giữa màn hình) đóng vai trò cổng vào hệ thống (UC01, UC02, UC03):

* **Phần đầu (Banner):** Nền chàm `#4338CA` hiển thị tên ứng dụng và mô tả kênh truyền TCP/UDP.
* **Thông tin máy chủ và định danh:** Ô nhập địa chỉ IP máy chủ (mặc định `127.0.0.1`), cổng TCP (`1–65535`, mặc định `5000`) và tên hiển thị (tối đa 50 ký tự).
* **Lựa chọn vai trò:** Hai nút chọn chuyển đổi linh hoạt giữa **Giáo viên (Tạo phòng mới)** — hiển thị ô nhập tên phòng học, và **Học sinh (Vào bằng mã)** — tự động chuyển chữ in hoa và giới hạn 6 ký tự mã phòng.
* **Phản hồi lỗi rõ ràng:** Kiểm tra dữ liệu đầu vào trước khi gửi; trong lúc chờ máy chủ trả về `ROOM_STATE` hoặc `ERROR`, nút kết nối chuyển sang trạng thái bận và hiển thị thông báo tiếng Việt cụ thể nếu sai mã phòng, phòng đầy hoặc không kết nối được tới máy chủ.

> *(Gợi ý chèn Hình 3.1: Ảnh chụp màn hình `ConnectForm` ở hai chế độ Giáo viên tạo phòng và Học sinh nhập mã phòng).*

### 3.2.3. Màn hình bảng vẽ chính (`MainForm`)

`MainForm` (kích thước tối thiểu `1160 × 720`, mặc định `1380 × 840`) chia làm 5 vùng trực quan, hài hòa theo bố cục các phần mềm đồ họa quen thuộc:

| Vị trí | Thành phần | Chức năng & Điều khiển |
|---|---|---|
| **Phía trên (`Top`, cao 52 px)** | Thanh thuộc tính & điều khiển phiên | • `ColorPalettePanel`: 12 ô màu tròn phổ biến + nút `Màu...` mở `ColorDialog` (màu đang chọn có vòng viền chàm).<br>• Thanh trượt `TrackBar` chọn độ dày `1–50 px` kèm nhãn số pixel.<br>• Nút riêng Giáo viên (ẩn với Học sinh): `Khóa vẽ lớp` / `Mở vẽ lớp`, `Xóa bảng`, `Lưu .wbd`, `Mở .wbd`.<br>• Nút riêng Học sinh (ẩn với Giáo viên): `✋ Giơ tay xin vẽ` / `✋ Hạ tay xuống`.<br>• Nút chung: `Xuất PNG`, `Rời phòng`. |
| **Bên trái (`Left`, rộng 104 px)** | Thanh công cụ vẽ dọc | • 5 nút công cụ: `Bút (P)`, `Tẩy (E)`, `Thẳng (L)`, `Chữ nhật (R)`, `Ellipse (O)` (nút đang chọn tô nền `#4F46E5`, chữ trắng).<br>• 2 nút lịch sử: `Hoàn tác` (`Ctrl+Z`), `Làm lại` (`Ctrl+Y`) tự động mờ khi ngăn xếp rỗng. |
| **Trung tâm (`Fill`)** | Bảng vẽ `WhiteboardCanvas` | • Vùng giấy trắng tỷ lệ `16:9` (`1920 × 1080` logic) tự co giãn căn giữa trên nền `#EEF2F6` kèm đổ bóng mềm.<br>• Hiển thị nét vẽ mượt, vòng tròn xem trước cỡ bút của bản thân và con trỏ + nhãn tên màu của các thành viên khác. |
| **Bên phải (`Right`, rộng 268 px)** | Thẻ phòng & `MemberListPanel` | • Thẻ thông tin phòng hiển thị tên phòng, mã phòng 6 ký tự cỡ lớn (`Consolas` đậm) và nút `Sao chép`.<br>• Danh sách thành viên vẽ tùy biến (`OwnerDrawFixed`, cao 46 px/dòng): chấm màu con trỏ, tên, thẻ `[GV]`/`[HS]`, trạng thái `Được phép vẽ` / `Chỉ xem` / `✋ Đang xin quyền vẽ`.<br>• Hai nút thao tác nhanh (`Cấp/Thu quyền`, `Mời rời phòng`) và menu chuột phải (chỉ hiển thị với Giáo viên). |
| **Đáy (`Bottom`)** | Thanh trạng thái `StatusStrip` | Hiển thị liên tục: trạng thái kết nối (`● Đã kết nối` / `● Đang kết nối lại (k/5)...`), `Phòng: <Mã>`, `Quyền vẽ`, `Ping (ms)`, `FPS`, lưu lượng `↑ / ↓ KB/s` và tọa độ logic `(X, Y)`. |

Toàn bộ nút chức năng đều được gắn `ToolTip` giải thích bằng tiếng Việt kèm phím tắt tương ứng: `P` (Bút), `E` (Tẩy), `L` (Đường thẳng), `R` (Chữ nhật), `O` (Ellipse), `Ctrl+Z` (Hoàn tác), `Ctrl+Y` (Làm lại), `Ctrl+S` (Lưu `.wbd` với Giáo viên / Xuất PNG với Học sinh) và lăn bánh xe chuột để tăng/giảm độ dày nét.

> *(Gợi ý chèn Hình 3.2: Ảnh chụp màn hình `MainForm` phía Giáo viên khi đang giảng bài; Hình 3.3: Ảnh chụp màn hình `MainForm` phía Học sinh thấy các nút quản trị đã được ẩn và nút `Giơ tay xin vẽ`).*

### 3.2.4. Giao diện quản trị máy chủ (`WhiteboardServer`)

`WhiteboardServer` chạy dưới dạng ứng dụng Console `.NET 9`. Khi khởi động, chương trình tự động liệt kê tất cả địa chỉ IPv4 LAN khả dụng (loại bỏ loopback) cùng cổng TCP (`5000`) và UDP (`5001`) để giáo viên và học sinh trong phòng máy dễ dàng kết nối. Quản trị viên có thể nhập trực tiếp các lệnh:

* `stats`: in số kết nối hiện tại, tổng kết nối đã nhận, số phòng đang mở, tổng nét đã chốt, lưu lượng tích lũy TCP/UDP và tốc độ `KB/s` tức thời.
* `rooms`: liệt kê mã phòng, tên phòng, sĩ số (`hiện tại/tối đa`), số nét và trạng thái khóa vẽ.
* `quit`: dừng máy chủ an toàn, đóng các socket và giải phóng tài nguyên.

> *(Gợi ý chèn Hình 3.4: Ảnh chụp màn hình Console `WhiteboardServer` sau khi chạy lệnh `rooms` và `stats`).*

---

## 3.3. THIẾT KẾ CHỨC NĂNG

### 3.3.1. Phân hệ thư viện dùng chung (`WhiteboardShared`)

Thư viện `WhiteboardShared` bảo đảm tính thống nhất nhị phân giữa máy chủ và client:

* **Phần đầu gói tin và phân khung (`PacketHeader`, `PacketFraming`):** Đọc/ghi 8 byte theo chuẩn Little-Endian bằng `BinaryPrimitives`. Trên luồng TCP, `ReadPacketAsync` đọc đủ 8 byte phần đầu rồi dùng `Stream.ReadExactlyAsync` đọc đủ `PayloadLength` byte dữ liệu, giải quyết hoàn toàn hiện tượng dính gói hoặc cắt gói của TCP.
* **Nén tọa độ (`CoordinateCodec`):** Mỗi lần lấy mẫu `MouseMove`, các điểm cách điểm trước dưới `2 px` (`MinPointDistanceSq = 4`) bị loại bỏ. Khi gửi `POINTS_LIVE`, danh sách điểm được mã hóa qua ba bước: lưu điểm đầu `(X0, Y0)` dạng `Int16`, tính độ lệch `(dx, dy)` so với điểm liền trước, ánh xạ ZigZag thành số nguyên không dấu và ghi theo chuẩn `Varint` (LEB128). Với nét đã hoàn tất (`Pen`/`Eraser` có trên 6 điểm), `WhiteboardCanvas` áp dụng thêm thuật toán Ramer–Douglas–Peucker (`epsilon = 0.9`) trước khi chốt qua TCP.
* **Chia mảnh và ghép mảnh (`PacketFragmenter`, `PacketReassembler`):** Tự động tách payload > 32 KB thành nhiều gói nhỏ mang cờ `Fragmented` và `LastFragment` ở mảnh cuối, đồng thời giới hạn kích thước ghép tối đa `16 MB` (`MaxReassembledSize`) để chống tràn bộ nhớ.

### 3.3.2. Phân hệ máy chủ (`WhiteboardServer`)

Bảng 3.1 tóm tắt trách nhiệm các lớp chính trong `WhiteboardServer`.

| Lớp | Vai trò cài đặt |
|---|---|
| `WhiteboardServerHost` | Khởi tạo `TcpListener(5000)` và `UdpClient(5001)` (tắt `SIO_UDP_CONNRESET` trên Windows), chấp nhận kết nối bất đồng bộ với `NoDelay = true`, cấp `ClientId` và `SessionToken` 32-bit ngẫu nhiên, chạy vòng lặp heartbeat mỗi 5 giây (ngắt kết nối sau 15 giây im lặng). |
| `ClientSession` | Đại diện một phiên client; sở hữu `Channel<ReadOnlyMemory<byte>>` có giới hạn (`4096` phần tử) kèm tác vụ gửi nền riêng (`RunSendLoopAsync`) và khóa `_enqueueLock` giúp các mảnh của một gói lớn không bị xen kẽ khi nhiều luồng broadcast cùng lúc. Tích hợp bộ giới hạn tần suất (`200` gói UDP/giây, `50` gói chốt TCP/giây). |
| `Room` & `RoomManager` | `RoomManager` quản lý các phòng theo mã 6 ký tự (bỏ `O, 0, I, 1`). Mỗi `Room` dùng `ConcurrentDictionary<ushort, ClientSession>` cho thành viên và `System.Threading.Lock` (.NET 9) bảo vệ danh sách `Stroke`, cấp `Sequence` tăng dần duy nhất. Nếu chủ phòng thoát, quyền chủ phòng tự động chuyển cho thành viên phù hợp tiếp theo hoặc đóng phòng khi trống. |
| `MessageDispatcher` | Xử lý 16 loại thông điệp TCP và **kiểm tra quyền trực tiếp tại máy chủ**: chỉ giáo viên được `CREATE_ROOM`, chỉ `HostId` được `CLEAR_BOARD`, `LOAD_BOARD`, `SET_PERMISSION`, `KICK`; chỉ người có `CanDraw == true` mới được `STROKE_COMMIT`, `UNDO`, `REDO`; chỉ `OwnerId == ClientId` mới được hoàn tác/làm lại nét của mình. |
| `UdpPacketHandler` & `Broadcaster` | Xác thực mỗi datagram UDP bằng cặp `(ClientId, SessionToken)` và kiểm tra `PayloadLength <= 1200` byte; loại bỏ gói đến trễ/trùng bằng `SequenceHelper.IsNewer` (RFC 1982); chuyển tiếp gói `POINTS_LIVE` (khi `CanDraw == true`) và `CURSOR` tới các thành viên còn lại trong phòng. Hỗ trợ lệnh `chaos <loss%> <delayMs>` giả lập mất gói và độ trễ UDP để kiểm chứng khả năng tự phục hồi của kênh TCP. |
| `LanDiscoveryResponder` | Lắng nghe gói UDP Broadcast (`WB_DISCOVER_V1`) trên cổng `5002` và phản hồi thông tin máy chủ (`TCP/UDP port`, tên máy, số phòng, số kết nối) phục vụ nút **Quét LAN** trên Client. |

Cơ chế kiểm tra tuần tự gói UDP và đối chiếu quyền tại máy chủ giúp hệ thống an toàn ngay cả khi client bị can thiệp giao diện (không phụ thuộc vào việc ẩn nút ở phía Client).

### 3.3.3. Phân hệ ứng dụng Client (`WhiteboardClient`)

1. **Tách luồng mạng và luồng giao diện (tránh treo UI):**
   * `NetworkClient` chạy hai tác vụ nền đọc TCP và UDP, chuyển toàn bộ thông điệp nhận được vào hàng đợi an toàn đa luồng `IncomingEventQueue` (`ConcurrentQueue<NetworkEvent>`).
   * `MainForm` dùng `System.Windows.Forms.Timer` chu kỳ **16 ms** (~60 FPS) để rút tối đa 64 sự kiện mỗi nhịp, cập nhật `BoardState`, gọi `StrokeBatcher.FlushIfDue` (gom điểm vẽ `POINTS_LIVE` mỗi **20 ms** và giới hạn `CURSOR` tối đa **20 Hz**) và yêu cầu vẽ lại bảng.
2. **Hiển thị mượt với GDI+ (`WhiteboardCanvas`):**
   * Duy trì một `Bitmap` đệm (`1920 × 1080`, `Format32bppPArgb`) lưu toàn bộ nét đã chốt. Khi có nét mới chốt đúng thứ tự (`STROKE_COMMITTED`), canvas vẽ bổ sung trực tiếp nét đó lên `Bitmap` đệm và chỉ gọi `Invalidate(Rectangle)` cho vùng hình chữ nhật bao quanh nét thay đổi.
   * Khi có thao tác thay đổi lịch sử (`ROOM_STATE`, `UNDO`, `REDO`, `CLEAR_BOARD`), `Bitmap` đệm được dựng lại sạch sẽ theo thứ tự `Sequence`.
   * Trong `OnPaint`, hệ thống bật `DoubleBuffered`, `SmoothingMode.AntiAlias`, vẽ `Bitmap` đệm co giãn theo tỷ lệ `16:9` của cửa sổ, áp dụng phép biến đổi `Matrix` để vẽ các nét đang vẽ dở (`LiveRemoteStrokes`, `LocalActiveStroke`) với đầu nét tròn (`LineCap.Round`, `LineJoin.Round`, `DrawCurve`) và cuối cùng vẽ con trỏ kèm nhãn tên của các thành viên.
3. **Tự động kết nối lại (`Auto-Reconnect`) và Giám sát mạng trực tiếp:**
   * Khi kết nối TCP bị gián đoạn ngoài ý muốn (`DisconnectedEvent`), `MainForm` giữ nguyên phiên làm việc, hiển thị trạng thái `● Đang kết nối lại (k/5)...` và gọi `NetworkClient.ReconnectAndRejoinAsync` tối đa 5 lần (mỗi lần cách nhau 2 giây). Nếu thành công, client nhận lại toàn bộ `ROOM_STATE` nén Deflate và khôi phục bảng vẽ mà người dùng không cần đăng nhập lại.
   * Ngoài ra, nút **Mạng** trên thanh công cụ mở cửa sổ `NetworkStatsForm` cập nhật mỗi 250 ms số gói TCP/UDP gửi/nhận, số gói UDP bị loại theo RFC 1982 và tỷ lệ tiết kiệm băng thông trực tiếp so với JSON; nút **Quét LAN** trên `ConnectForm` (`LanDiscoveryClient`) gửi UDP Broadcast tới `255.255.255.255:5002` giúp tự động phát hiện máy chủ trong mạng cục bộ.

---

## 3.4. THIẾT KẾ KHÁC: KIỂM THỬ, ĐO ĐẠC VÀ ĐÁNH GIÁ

### 3.4.1. Kiểm thử đơn vị (`WhiteboardShared.Tests`)

Nhóm xây dựng 29 test case tự động bằng **xUnit** kiểm chứng toàn bộ tầng mã hóa, đóng khung và đồng bộ của `WhiteboardShared`. Kết quả thực thi lệnh `dotnet test WhiteboardSolution.sln --no-build` đạt **29/29 PASS (0 thất bại, 0 bỏ qua, thời gian chạy 88 ms)**. Các nhóm test tiêu biểu gồm:

* `CoordinateCodecTests`: đối chiếu chính xác ánh xạ ZigZag (Bảng 2.9), mã hóa `300 -> 0xAC 0x02` (Bảng 2.10), chuỗi byte Hình 2.9 (`0x04 0x64 0x00 0xC8 0x00 0x06 0x02 0x04 0x03 0x01 0x07`), round-trip 500 điểm, lọc điểm `< 2 px` và giản lược Ramer–Douglas–Peucker.
* `PacketFramingAndFragmentationTests`: kiểm chứng `PacketHeader` 8 byte, đọc luồng TCP bị phân mảnh từng 7 byte qua loopback socket, chia và ghép mảnh gói `110.000 byte` (> 65.535 byte), và phép so sánh quay vòng `SequenceHelper.IsNewer(1, 65535) == true`.
* `PacketSerializerAndWbdTests`: kiểm chứng tuần tự hóa toàn bộ thông điệp điều khiển, nén Deflate cho `ROOM_STATE` và định dạng tệp `.wbd`.

### 3.4.2. Kịch bản kiểm thử chức năng với 1 Giáo viên và 2 Học sinh

Nhóm thiết kế kịch bản kiểm thử tích hợp tương tác giữa 1 máy chủ `WhiteboardServer` và 3 tiến trình `WhiteboardClient` (1 Giáo viên `GV`, 2 Học sinh `HS1`, `HS2`) bao phủ toàn bộ UC01–UC20:

| Bước | Thao tác kiểm thử | Kết quả kỳ vọng |
|---|---|---|
| 1 | `GV` tạo phòng mới; `HS1` nhập mã 6 ký tự tham gia. | `GV` nhận mã phòng; `HS1` thấy danh sách 2 thành viên và bị ẩn các nút quản trị (`Khóa vẽ`, `Xóa bảng`, `Lưu/Mở .wbd`, `Mời rời phòng`). |
| 2 | `GV` dùng Bút, Đường thẳng, Hình chữ nhật, Ellipse đổi màu và cỡ nét; di chuột trên bảng. | `HS1` thấy nét vẽ tạm thời (UDP) và con trỏ kèm tên của `GV` gần như tức thời; sau khi nhả chuột nét được chốt qua TCP; co giãn cửa sổ vẫn giữ đúng vị trí tỷ lệ `1920 × 1080`. |
| 3 | `HS2` tham gia phòng sau khi bảng đã có nhiều nét. | `HS2` nhận gói `ROOM_STATE` nén Deflate và dựng lại đầy đủ toàn bộ bảng vẽ. |
| 4 | `HS1` vẽ 2 nét, nhấn `Ctrl+Z` rồi `Ctrl+Y`; `HS2` nhấn `Xuất PNG`. | Chỉ nét của `HS1` được hoàn tác/làm lại trên cả 3 máy; ảnh PNG xuất ra đạt độ phân giải `1920 × 1080`. |
| 5 | `GV` bật `Khóa vẽ lớp`; `HS1` nhấn `✋ Giơ tay xin vẽ`; `GV` cấp quyền riêng cho `HS1`. | `HS2` không vẽ được (báo lỗi quyền); biểu tượng giơ tay hiện cạnh tên `HS1` trên máy `GV`; sau khi cấp quyền chỉ `HS1` và `GV` vẽ được. |
| 6 | `GV` lưu `.wbd`, xóa toàn bộ bảng, sau đó mở lại tệp `.wbd` và mời `HS2` rời phòng. | Cả phòng trắng bảng khi xóa và khôi phục toàn bộ nét khi nạp `.wbd`; `HS2` nhận thông báo bị mời rời phòng và thoát về màn hình kết nối. |
| 7 | Tạm ngắt rồi khởi động lại kết nối/máy chủ trong < 10 giây; kiểm tra lệnh `stats`, `rooms` trên máy chủ. | Client tự động kết nối lại (`Đang kết nối lại k/5`), vào lại phòng và đồng bộ bảng; Console máy chủ hiển thị đúng số phòng, kết nối và lưu lượng. |

### 3.4.3. Đo đạc hiệu năng nén tọa độ và tải 50 Client thực tế

Sử dụng công cụ `WhiteboardBenchmark` chạy trên mạng loopback (`127.0.0.1:5000`) kết nối trực tiếp tới `WhiteboardServer` trong 5 giây, nhóm thu được các số liệu thực tế tại Bảng 3.2 và Bảng 3.3.

**Bảng 3.2: Kết quả đo kích thước dữ liệu tọa độ thực tế theo phương án mã hóa**

| Số điểm | JSON (byte) | Float32 (byte) | Int16 (byte) | Delta + ZigZag + Varint (byte) | Byte / điểm | Tỷ lệ so với JSON |
|---:|---:|---:|---:|---:|---:|---:|
| 50 | 951 | 400 | 200 | **103** | 2,06 | **10,8%** (giảm ~9,2 lần) |
| 200 | 3.601 | 1.600 | 800 | **404** | 2,02 | **11,2%** (giảm ~8,9 lần) |
| 1.000 | 17.585 | 8.000 | 4.000 | **2.004** | 2,00 | **11,4%** (giảm ~8,8 lần) |

* **Kiểm thử gói tin > 65.535 byte & tệp `.wbd`:** Một snapshot gồm 450 nét (90.000 điểm) sau khi nén Deflate có kích thước `109.945 byte`, được `PacketFragmenter` tự động chia thành `4 mảnh` TCP (≤ 32 KB/mảnh) và ghép lại khớp hoàn toàn 450 nét; lưu thành tệp `.wbd` đạt `109.950 byte` và giải mã khôi phục nguyên vẹn 450 nét.

**Bảng 3.3: Kết quả giả lập tải 50 Client vẽ đồng thời trong 5 giây**

| Tiêu chí đo đạc | Kết quả thực tế | Đánh giá so với mục tiêu (mục 1.1.5) |
|---|---|---|
| Số client kết nối & vào phòng | **50 / 50 client** | Đạt tối thiểu 50 client/phòng |
| Kiểm thử `LOAD_BOARD` > 65 KB trực tuyến | Nạp `76.747 byte` nén (320 nét) thành công | Đạt (xử lý tốt gói lớn hơn 65.535 byte) |
| Tổng nét vẽ đồng bộ cuối phiên | **1.470 nét** (320 nét nạp sẵn + 1.150 nét mới) | Nhất quán **100%** `Sequence` trên cả 50 client (**PASS**) |
| Độ trễ khứ hồi RTT (`PING/PONG`) | **Min 0,60 ms \| Avg 5,49 ms \| P95 10,87 ms \| Max 30,82 ms** | Đạt xuất sắc (mục tiêu `< 100 ms`) |
| Tổng băng thông đo được | `↑ 104,3 KB/s \| ↓ 3.676,5 KB/s` | Hoạt động ổn định, không nghẽn luồng broadcast |

---

## 3.5. KẾT LUẬN CHƯƠNG 3

Chương 3 đã trình bày đầy đủ quá trình hiện thực hóa hệ thống từ thiết kế giao diện tiếng Việt trực quan trên Windows Forms + GDI+, cấu trúc các lớp xử lý mạng bất đồng bộ TCP/UDP cho đến các tối ưu đồng bộ hóa và chia mảnh gói tin. Kết quả kiểm thử đơn vị (29/29 PASS) và thử nghiệm tải 50 client đồng thời (độ trễ trung bình 5,49 ms, giảm kích thước tọa độ xuống ~11% so với JSON, đồng bộ nhất quán 100%) chứng minh kiến trúc đã đề ra ở Chương 1 và Chương 2 hoạt động chính xác và đạt hiệu năng cao.

---

# KẾT LUẬN VÀ HƯỚNG PHÁT TRIỂN

## 1. Kết luận

Qua quá trình nghiên cứu lý thuyết và triển khai đồ án **"Bảng trắng cộng tác thời gian thực"**, nhóm đã hoàn thành toàn bộ mục tiêu và yêu cầu đặt ra:

* **Về kiến thức lập trình mạng:** Làm chủ lập trình socket ở mức thấp với `System.Net.Sockets` trên `.NET 9`; kết hợp hiệu quả giữa kênh TCP (tin cậy, tắt thuật toán Nagle, phân khung length-prefix và chia mảnh) và kênh UDP (độ trễ thấp, xác thực bằng token phiên, chống gói cũ/trùng bằng phép so sánh quay vòng RFC 1982); vận dụng mô hình `Producer–Consumer` với `System.Threading.Channels` để bảo đảm một client chậm không làm nghẽn cả phòng.
* **Về đồ họa và tối ưu dữ liệu:** Cài đặt thành công bảng vẽ GDI+ trên hệ tọa độ logic `1920 × 1080` với đệm kép, `Bitmap` đệm, vẽ lại theo vùng và khử răng cưa; áp dụng nén **Delta + ZigZag + Varint** giảm dữ liệu tọa độ xuống còn ~2 byte/điểm (~11% kích thước JSON) và nén Deflate cho ảnh chụp bảng cùng tệp `.wbd`.
* **Về sản phẩm phần mềm:** Xây dựng hoàn chỉnh giải pháp gồm máy chủ đa phòng, ứng dụng client giao diện tiếng Việt đầy đủ tính năng vẽ cơ bản lẫn nâng cao (phân quyền giáo viên/học sinh, giơ tay, mời rời phòng, lưu/mở `.wbd`, xuất PNG, tự động kết nối lại), bộ Unit Test xUnit và công cụ đo tải 50 client.

## 2. Hạn chế còn tồn tại

* **Bảo mật đường truyền:** Dữ liệu nhị phân hiện truyền thuần trên TCP/UDP chưa mã hóa bằng TLS/DTLS, chỉ phù hợp mạng LAN hoặc môi trường tin cậy.
* **Lưu trữ bền vững:** Dữ liệu phòng học lưu trên bộ nhớ RAM của máy chủ; khi máy chủ tắt đột ngột, phòng học chưa được tự động lưu vào cơ sở dữ liệu để khôi phục ngay.
* **Vượt NAT giữa các mạng:** Giao thức UDP yêu cầu máy chủ có địa chỉ IP truy cập trực tiếp (LAN hoặc đã mở cổng), chưa hỗ trợ cơ chế STUN/TURN cho mạng có NAT đối xứng nghiêm ngặt.
* **Hỗ trợ đa nền tảng cho Client:** Máy chủ Console chạy đa nền tảng, nhưng Client sử dụng Windows Forms + GDI+ nên chỉ chạy trên hệ điều hành Windows.

## 3. Hướng phát triển

* **Mã hóa và xác thực:** Bọc kênh TCP bằng `SslStream` (TLS 1.3) và bổ sung tài khoản đăng nhập cho giáo viên/học sinh.
* **Mở rộng loại đối tượng bảng:** Bổ sung công cụ nhập văn bản (Text), chèn hình ảnh minh họa, con trỏ laser tạm thời, phóng to/thu nhỏ và kéo bảng (pan/zoom), cũng như hỗ trợ nhiều trang bảng (multi-page slides) trong một buổi học.
* **Lưu trữ và cộng tác đa phương tiện:** Tích hợp lưu vết lịch sử phòng định kỳ xuống cơ sở dữ liệu (SQLite/PostgreSQL) và kết hợp truyền âm thanh (VoIP) hoặc chia sẻ màn hình để tạo thành lớp học trực tuyến hoàn chỉnh.
* **Nâng cấp phiên bản nền tảng:** Chuyển `<TargetFramework>` từ `.NET 9` sang `.NET 10` (LTS) khi triển khai dài hạn, hoặc xây dựng thêm phiên bản Client web/đa nền tảng (Avalonia / Blazor + WebSocket) để học sinh dùng được trên macOS, Linux và thiết bị di động.

---

# TÀI LIỆU THAM KHẢO

*(Giữ nguyên các tài liệu [1]–[21] đã liệt kê ở cuối Chương 2 và bổ sung các tài liệu kỹ thuật sử dụng trong Chương 3 dưới đây)*

* **[1]–[21]** *(Tham khảo danh mục tài liệu từ [1] đến [21] trong phần Tài liệu tham khảo hiện có của báo cáo).*
* **[22]** xUnit.net, *xUnit.net Documentation – Free, open source, community-focused unit testing tool for .NET*, https://xunit.net/, truy cập ngày 16/12/2026.
* **[23]** Microsoft, *Lock Class (`System.Threading.Lock`) – .NET 9 API Reference*, https://learn.microsoft.com/en-us/dotnet/api/system.threading.lock, truy cập ngày 16/12/2026.
