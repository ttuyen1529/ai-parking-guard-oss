# 01. Kiến trúc tổng thể

> Thuộc bộ [thiết kế kỹ thuật](README.md). Căn cứ: [kế hoạch v1.0](../ai-parking-guard-plan.md) (ưu tiên cao nhất), [thiết kế v0.2](../ai-parking-guard-thiet-ke.md), [Codex review](../codex-review.md).

## 1.1 Bối cảnh hệ thống

```mermaid
flowchart LR
  subgraph Quan["Cửa hàng (LAN)"]
    CAM["Camera IP / analog"] --> NVR["Đầu ghi NVR/DVR"]
    NVR -- "sự kiện ISAPI / Dahua CGI / ONVIF" --> EDGE
    NVR -- "RTSP sub stream" --> EDGE
    CAM -. "RTSP trực tiếp (nếu không qua NVR)" .-> EDGE
    EDGE["Edge box = PC Windows có sẵn<br/>(dịch vụ apg-edge)"]
    EDGE -- "WebSocket + REST" --> COUNTER["Màn hình quầy<br/>(trình duyệt trên PC / tablet / Android cũ)"]
    EDGE -- "âm thanh qua apg-tray" --> SPK["Loa PC = chuông quầy"]
    EDGE -- "ISAPI/CGI (P2)" --> SIREN["Còi / đèn / loa trên camera"]
    STAFF["Điện thoại nhân viên trong LAN"] -- "PWA" --> EDGE
  end
  EDGE -- "chỉ metadata, outbound TLS (tùy chọn)" --> CLOUD["Cloud nhẹ (máy chủ ở VN)<br/>heartbeat, push relay, OTA"]
  CLOUD -- "push" --> OWNER["Điện thoại chủ quán (ngoài quán)"]
  EDGE -. "Telegram Bot API (đang chờ quyết định)" .-> OWNER
```

Ba quyết định định hình toàn bộ kiến trúc:

1. **Edge là nguồn sự thật.** Mọi phân tích, lưu trữ và cảnh báo cục bộ chạy trên máy của quán. Mất Internet thì chuông quầy và màn hình quầy vẫn chạy.
2. **Đầu ghi là cảm biến rẻ nhất.** Sự kiện của đầu ghi là đầu vào chính của MVP-0 và là "cò đánh thức" của MVP-1. Pipeline AI không chạy toàn thời gian ở tốc độ cao.
3. **Cloud là tùy chọn, bật theo gói kinh doanh, không có trong pilot MVP-0.** Có một việc edge không tự làm được: báo "máy đã tắt", vì máy chết không tự gửi tin. Khi chưa có cloud, việc này chỉ làm được nếu màn hình quầy chạy trên một thiết bị khác (tablet, điện thoại) và có người ở gần; khi có cloud thì cloud làm dead-man switch (xem [07](07-van-hanh.md#75-giám-sát)).

## 1.2 Thành phần

| Thành phần | Chạy ở đâu | Vai trò | Pha |
|---|---|---|---|
| `apg-edge` | Windows Service (.NET 10, session 0) | Tiến trình chính: kết nối đầu ghi, luật, cảnh báo, API, DB, lưu media | MVP-0 |
| `apg-vision` | Tiến trình con do `apg-edge` khởi động và giám sát | Kéo RTSP, giải mã phần cứng, chuyển động, bộ đệm trước sự kiện, suy luận ONNX, ByteTrack, hình học | MVP-1 (MVP-0 chỉ dùng ảnh chụp) |
| `apg-tray` | Ứng dụng khay nhỏ (.NET, WinForms `NotifyIcon`) trong phiên người dùng, tự chạy khi đăng nhập | Phát chuông, hiện toast, mở màn hình quầy, **báo động khi dịch vụ chết** | MVP-0 |
| Web app (`web/`) | Phục vụ tĩnh bởi `apg-edge`, chạy trong trình duyệt | 3 bề mặt: **Quầy**, **Cài đặt/Lắp đặt**, **Chủ quán** | MVP-0 |
| App Android | Điện thoại cũ | Màn hình quầy + chuông + nhận push khi màn hình tắt | P2 (TUY-131) |
| Cloud | Máy chủ đặt tại VN | Đăng ký thiết bị, heartbeat, push relay, manifest cập nhật | Theo gói kinh doanh, không có trong pilot MVP-0 |
| Chuông ESP32 | Thiết bị 150–400 nghìn | Còi 12V qua relay, nhận lệnh HTTP trong LAN | Tùy chọn P2 |
| Nghiên cứu (`research/`, Python) | Máy của đội phát triển, **không cài ở quán** | Huấn luyện, lượng tử hóa INT8, xuất ONNX, đo đạc mô hình | Suốt dự án |

**Vì sao vẫn giữ `apg-tray`:** dịch vụ Windows chạy ở session 0 nên không hiện được cửa sổ hay toast cho người ở quầy. Phát âm thanh trực tiếp từ dịch vụ qua WASAPI là phương án sẽ thử, nhưng chưa chắc ổn định trên mọi bản Windows. Quan trọng hơn, khi dịch vụ chết thì phải có **một tiến trình khác** kêu lên, và tray làm đúng việc đó. Tray viết bằng C#, khoảng 2 MB, kết nối tới `apg-edge` qua WebSocket `ws://127.0.0.1:8640/api/v1/stream` như mọi client khác.

## 1.3 Bên trong `apg-edge` và `apg-vision`

```mermaid
flowchart TB
  subgraph Core["apg-edge (.NET 10, Generic Host)"]
    CONN["Connectors<br/>hikvision · dahua · onvif"] --> NORM["Chuẩn hóa NvrEvent"]
    NORM --> BUS(("Event bus<br/>System.Threading.Channels"))
    BUS --> R0["Rules R0 (MVP-0)"]
    BUS --> SLOT["Slot & Ticket engine (MVP-1)"]
    SLOT --> RULES["Rules R1/R6/R8 + chấm điểm"]
    R0 --> ALM["Alert manager<br/>gộp trùng, cấp độ, kênh"]
    RULES --> ALM
    ALM --> CH["Kênh: WebSocket quầy · tray · còi camera · (Telegram: đang chờ)"]
    API["ASP.NET Core (Kestrel)<br/>REST + WebSocket"] <--> BUS
    DBW["DB writer (SQLite WAL)"] <--> BUS
    MEDIA["Media: ảnh chụp, clip, xóa theo hạn"] <--> BUS
    HEALTH["Health monitor + supervisor apg-vision"] --> BUS
  end
  subgraph VIS["apg-vision (.NET 10, tiến trình con, MVP-1)"]
    RTSP["FFmpeg (LGPL) qua binding .NET<br/>giải mã D3D11VA, 1 luồng/camera"] --> MOT["Motion ROI"]
    RTSP --> RING["Ring buffer gói tin 15 s"]
    MOT --> DET["OpenVINO API (IR)<br/>YOLOX-Tiny INT8"]
    DET --> TRK["ByteTrack (C#)"]
    TRK --> GEO["Homography → mét"]
    TRK --> REID["OSNet x0.25 INT8 (theo yêu cầu)"]
  end
  GEO -- "tracklets + footprint (named pipe)" --> SLOT
  REID -- "embedding (chỉ RAM)" --> SLOT
  NORM -- "gợi ý đánh thức" --> RTSP
  RING -- "cắt clip khi được yêu cầu" --> MEDIA
```

**Vì sao tách 2 tiến trình:** .NET không có GIL, nên trong mỗi tiến trình dùng luồng và `Channel<T>` là đủ. Lý do tách là **cách ly lỗi mã native**: FFmpeg, ONNX Runtime và OpenVINO đều là thư viện C/C++. Nếu một luồng camera hỏng làm sập tiến trình thì chỉ `apg-vision` chết. `apg-edge` vẫn giữ luật R0, cảnh báo và API, rồi khởi động lại `apg-vision` sau 2 s và phát trạng thái suy giảm (mục 1.6). Hai tiến trình nói chuyện qua named pipe với thông điệp MessagePack. Khung hình không đi qua ranh giới này, chỉ có metadata (detection, track, footprint, embedding) và lệnh cắt clip.

**Đã làm (TUY-115, 23/11/2026), khác bản thiết kế ở hai chỗ:** (1) giao tiếp bằng **stdin/stdout, mỗi dòng một JSON** (`Apg.Core/Parking/VisionIpc.cs`) thay cho named pipe + MessagePack: đơn giản, chạy mọi nền, đủ cho vài chục tin mỗi giây; đổi sang pipe sau nếu cần. (2) Máy trạng thái ô/vé (`ParkingPipeline`) chạy **trong apg-vision**, vì gán chủ xe cần crop người ngay lúc mở vé; apg-vision gửi lên vé, lượt rời đã chấm điểm, ô, lần ra cửa và số liệu, apg-edge lưu DB, đưa lượt rời qua Alert manager (shadow cho tới khi bật `vision.live`) và gửi xuống trạng thái giám sát, chế độ xếp xe, camera cửa còn sống và các lần ra cửa từ đầu ghi. `VisionSupervisor` chạy một tiến trình cho mỗi camera bãi xe bật AI, đã hiệu chỉnh và có `stream_url`; URL RTSP có mật khẩu chỉ truyền qua biến môi trường `APG_SOURCE`.

## 1.4 Luồng dữ liệu chính

### MVP-0: sự kiện đầu ghi ngoài giờ (R0)

```mermaid
sequenceDiagram
  participant NVR as Đầu ghi
  participant C as Connector
  participant R as Rule R0
  participant A as Alert manager
  participant Q as Quầy / tray
  participant T as Telegram (opt-in)
  NVR->>C: fielddetection start, ch2, target=human
  C->>R: NvrEvent(kind=intrusion, camera=cam_2)
  R->>R: camera đang "armed"? trong lịch? chống dội 20 s
  R->>C: lấy ảnh chụp kênh 2
  C-->>R: JPEG
  R->>A: Incident(rule=R0, severity=high)
  A->>Q: alert.created (WebSocket) + chuông
  A->>T: ảnh + "Có người vào khu để xe lúc 23:14" (nếu chủ quán bật)
  Q->>A: phản hồi "Đã kiểm tra, bình thường"
```

### MVP-1: xe rời đi ban ngày

1. `apg-vision` chạy chế độ nhàn (chỉ giải mã khung I, khoảng 0,5 fps). Chuyển động trong ROI bãi xe hoặc sự kiện đầu ghi chuyển sang chế độ hoạt động (5–8 fps) trong 45 giây, gia hạn khi còn chuyển động.
2. `apg-vision` trả về detection và tracklet, kèm **footprint trên mặt đất bằng mét** (qua homography, xem [03](03-pipeline-ai.md)).
3. Slot engine cập nhật trạng thái ô (có xe / trống / không rõ). Ô chuyển sang có xe ổn định thì mở **vé xe** (ticket), gán chủ xe nếu đủ chắc chắn.
4. Khi xe của một vé di chuyển, engine theo dõi đến khi xe **vượt vạch ra kèm chuyển động hướng ra ngoài kéo dài**. Đó là một **lượt rời** (departure).
5. Rules chấm điểm lượt rời (R1, R6, R8, hệ số R5). Alert manager quyết định im lặng, thông báo mềm hay cảnh báo. Ở shadow mode chỉ ghi log.

## 1.5 Triển khai theo tầng phần cứng

| Tầng (theo plan) | Cài gì | Chế độ |
|---|---|---|
| T0 + T1: đầu ghi + PC Windows | `apg-edge` + `apg-tray` (MVP-1 thêm `apg-vision`) | MVP-0: chỉ sự kiện. MVP-1: thêm AI 1 camera |
| T0 + T2: đầu ghi + Android | P2: app Android nghe sự kiện đầu ghi, làm màn hình quầy và chuông. Suy luận trên điện thoại chỉ sau khi máy qua bài kiểm tra từng máy | P2 |
| T4: mini PC cũ | Cùng bộ cài Windows, hoặc bản Linux ở P2 (TUY-136): .NET 10, ONNX Runtime và FFmpeg đều chạy trên Linux, chỉ thay lớp `Platform` (DPAPI, dịch vụ, âm thanh) | Dự phòng |

Không dùng Docker trên máy quán (plan, review của Fable). Không yêu cầu mở cổng router.

## 1.6 Chế độ quán và trạng thái suy giảm

**Chế độ quán** được chọn ở bước nghiệm thu (TUY-125) và lưu trong `site.mode`:

| Chế độ | Khi nào | Luật được bật |
|---|---|---|
| `full` | Dắt xe thật qua mọi lối ra, cả ngày và hồng ngoại, đều phát hiện được | R0 + R1/R6/R8 |
| `after_hours_only` | Góc camera hoặc máy không đủ cho ban ngày | R0 |
| `unsupported` | Không có sự kiện đầu ghi dùng được và không chạy được AI | Không bật, gợi ý thiết bị |

**Trạng thái suy giảm lúc chạy** (hiển thị nổi bật ở quầy, Codex review mục 4):

| Mã | Phát hiện bằng | Hệ quả | Hiển thị |
|---|---|---|---|
| `camera_offline` | Không nhận khung RTSP 15 s, hoặc đầu ghi báo `videoloss` | Ô của camera đó chuyển `unknown`, vé giữ nguyên, không sinh lượt rời | Băng đỏ "Camera X mất tín hiệu" + chuông 1 lần |
| `nvr_events_down` | Luồng sự kiện mất heartbeat 30 s, kết nối lại thất bại | R0 tắt với đầu ghi đó; MVP-1 chuyển sang tự phát hiện chuyển động | Băng đỏ "Không nhận được sự kiện từ đầu ghi" |
| `inference_slow` | p95 thời gian xử lý khung > 1,5 s trong 2 phút | Giảm fps, tắt ReID, cảnh báo vẫn chạy | Băng vàng |
| `cpu_contention` | CPU tổng > 90% trong 2 phút | Giảm ưu tiên worker, giảm fps | Băng vàng |
| `disk_low` | Ổ dữ liệu còn < 2 GB | Xóa clip cũ nhất sớm hơn hạn | Băng vàng |
| `clock_skew` | Giờ đầu ghi lệch giờ PC > 60 s | Dùng giờ nhận của PC cho logic | Thông tin cho người cài |
| `service_down` | Tray hoặc trình duyệt quầy mất WebSocket 10 s | (không còn gì chạy) | Tray phát âm báo khác hẳn chuông cảnh báo, màn hình quầy đỏ toàn trang |
| `host_offline` | (chỉ khi có cloud) Cloud không nhận heartbeat 5 phút trong giờ giám sát | | Push tới chủ quán "Hệ thống trông xe đã ngừng" |

Khi dịch vụ khởi động lại: vé đang mở được nạp lại từ DB nhưng **embedding ReID không còn** (chỉ giữ trong RAM, xem [06](06-du-lieu-va-api.md)), nên các vé này chuyển sang `owner_unknown` và chỉ còn R6/R8 hoạt động cho chúng. Slot engine chạy lại 30 giây "khởi động ấm" ở trạng thái `unknown` trước khi cho phép sinh lượt rời.
