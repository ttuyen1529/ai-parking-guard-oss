# 02. Tích hợp đầu ghi và RTSP

> Linear: TUY-107 (Hikvision), TUY-108 (Dahua), TUY-109 (ONVIF), TUY-115 (pipeline video). Mọi đường dẫn API dưới đây phải **kiểm chứng theo model, firmware và kênh** ở pha khảo sát (TUY-100). Kết quả ghi vào ma trận tương thích (bảng `device_capability`, xem [06](06-du-lieu-va-api.md)).

## 2.1 Mô hình connector

Mỗi đầu ghi hoặc camera nối trực tiếp là một `Device`. Mỗi `Device` có một connector cài cùng một interface:

```csharp
public interface IDeviceConnector : IAsyncDisposable
{
    Task<DeviceInfo> ProbeAsync(CancellationToken ct);                 // model, firmware, số kênh, năng lực
    Task<IReadOnlyList<Channel>> ListChannelsAsync(CancellationToken ct);
    Uri StreamUri(int channel, bool sub = true);
    IAsyncEnumerable<NvrEvent> EventsAsync(CancellationToken ct);      // luồng sự kiện dài hạn, tự kết nối lại
    Task<byte[]> SnapshotAsync(int channel, CancellationToken ct);      // JPEG
    Task TriggerOutputAsync(int channel, OutputKind kind, TimeSpan duration, CancellationToken ct); // còi/đèn (P2)
}
```

Sự kiện thô của mọi hãng được chuẩn hóa về một kiểu duy nhất:

```csharp
public enum NvrEventKind { Motion, LineCross, Intrusion, RegionEnter, RegionExit, VideoLoss, Tamper, IoAlarm, Heartbeat }
public enum EventState { Start, Stop, Pulse }
public enum EventTarget { Human, Vehicle, Unknown }   // "Vehicle" của đầu ghi thường là ô tô, có thể bỏ sót xe máy

public sealed record NvrEvent(
    string DeviceId,
    int Channel,                    // kênh trên đầu ghi, 1-based
    NvrEventKind Kind,
    EventState State,
    EventTarget Target,
    string? RuleId,                 // số thứ tự vùng/vạch trên đầu ghi
    LineDirection? Direction,       // AToB | BToA | Both
    DateTimeOffset? TsDevice,
    DateTimeOffset TsReceived,      // giờ PC, dùng cho mọi logic
    JsonElement Raw);               // bản gốc để debug, không lưu lâu
```

Cài đặt: `HttpClient` với `CredentialCache` (Digest), đọc luồng bằng `HttpCompletionOption.ResponseHeadersRead` và một parser multipart tự viết trên `PipeReader` (không cấp phát lại bộ đệm cho mỗi phần).

## 2.2 Hikvision (ISAPI)

| Việc | Lệnh | Ghi chú |
|---|---|---|
| Thông tin thiết bị | `GET /ISAPI/System/deviceInfo` | Model, firmware, serial |
| Kênh của NVR | `GET /ISAPI/ContentMgmt/InputProxy/channels` và `.../channels/status` | Kênh IP, online |
| Năng lực sự kiện | `GET /ISAPI/Event/capabilities` | Có `fielddetection`, `linedetection`, lọc người/xe không |
| **Luồng sự kiện** | `GET /ISAPI/Event/notification/alertStream` | HTTP dài hạn, `multipart/mixed`, mỗi phần là một `EventNotificationAlert` (XML, đời mới có JSON). Auth Digest |
| Ảnh chụp | `GET /ISAPI/Streaming/channels/{ch}01/picture` | `{ch}01` = main, `{ch}02` = sub |
| RTSP | `rtsp://user:pass@ip:554/Streaming/Channels/{ch}02` | `102` = kênh 1 sub stream |
| Đầu ra báo động (P2) | `PUT /ISAPI/System/IO/outputs/{id}/trigger` | Còi/đèn trên camera có thể ở endpoint riêng theo dòng (ColorVu/AcuSense), cần dò theo model |

Ánh xạ `eventType`:

| `eventType` | `NvrEvent.kind` |
|---|---|
| `VMD` | `motion` |
| `linedetection` | `line_cross` (đọc hướng từ `DetectionRegionList`) |
| `fielddetection` | `intrusion` |
| `regionEntrance` / `regionExiting` | `region_enter` / `region_exit` |
| `videoloss` | `video_loss` (nhiều firmware gửi `videoloss` trạng thái `inactive` định kỳ làm heartbeat) |
| `shelteralarm` | `tamper` |

`targetType` (`human`/`vehicle`) chỉ có ở dòng AcuSense. `eventState=active` lặp lại khoảng mỗi giây khi sự kiện còn diễn ra, nên connector tự gộp thành `start` và phát `stop` sau 3 giây không còn `active`.

## 2.3 Dahua (HTTP API / CGI)

| Việc | Lệnh | Ghi chú |
|---|---|---|
| Thông tin thiết bị | `GET /cgi-bin/magicBox.cgi?action=getSystemInfo` và `?action=getSoftwareVersion` | |
| **Luồng sự kiện** | `GET /cgi-bin/eventManager.cgi?action=attach&codes=[All]&heartbeat=5` | `multipart/x-mixed-replace`, mỗi phần là văn bản `Code=...;action=Start;index=0;data={...}`. Heartbeat mỗi 5 s. Auth Digest |
| Ảnh chụp | `GET /cgi-bin/snapshot.cgi?channel={ch}` | |
| RTSP | `rtsp://user:pass@ip:554/cam/realmonitor?channel={ch}&subtype=1` | `subtype=1` = sub stream |
| Đầu ra báo động (P2) | `configManager.cgi?action=setConfig&AlarmOut[...]` hoặc cấu hình còi/đèn trên camera TiOC | Cần dò theo model |

Ánh xạ `Code`: `VideoMotion` → `motion`; `CrossLineDetection` → `line_cross` (`data.Direction`); `CrossRegionDetection` → `intrusion`/`region_enter`/`region_exit` theo `data.Action`; `SmartMotionHuman`/`SmartMotionVehicle` → `motion` có `target`; `VideoLoss` → `video_loss`; `VideoBlind` → `tamper`. `index` là kênh 0-based, connector cộng 1. `data.Object.ObjectType` có thể là `Human`, `Vehicle`, `Motor`, `NonMotor` tùy đời; `Motor`/`NonMotor` ánh xạ về `vehicle`.

## 2.4 ONVIF (phương án chung)

- **Dò thiết bị:** WS-Discovery, gửi `Probe` multicast UDP `239.255.255.250:3702`, nhận `ProbeMatch` có XAddrs. Bổ sung quét cổng 80/554/8000/37777 trên subnet cho thiết bị tắt multicast.
- **Luồng video:** `GetProfiles` rồi `GetStreamUri` theo profile có độ phân giải thấp nhất.
- **Sự kiện:** `CreatePullPointSubscription` rồi vòng lặp `PullMessages` (timeout 10 s, tối đa 20 tin), `Renew` trước khi hết hạn. Topic thường gặp: `tns1:RuleEngine/CellMotionDetector/Motion`, `tns1:VideoSource/MotionAlarm`, `tns1:RuleEngine/LineDetector/Crossed`, `tns1:RuleEngine/FieldDetector/ObjectsInside`.
- **Thư viện:** client SOAP tối giản tự viết (khoảng 8 thao tác: Probe, GetDeviceInformation, GetProfiles, GetStreamUri, GetSnapshotUri, CreatePullPointSubscription, PullMessages, Renew) với WS-UsernameToken. Lý do: các thư viện ONVIF .NET hiện có đều nặng (WCF) hoặc ít được bảo trì.
- **Lưu ý (Codex):** hỗ trợ ONVIF streaming không có nghĩa là có sự kiện phân tích. Nhiều đầu ghi chỉ đẩy `Motion` thô qua ONVIF.

## 2.5 Hãng dùng cloud (Imou, Ezviz) và camera no-name

- Không có luồng sự kiện cục bộ ổn định. Nếu bật được RTSP thì dùng chuyển động do chính `apg-edge` tính (MVP-1). Nếu không bật được RTSP thì quán là `unsupported` cho đến khi có đầu ghi.
- Không gọi API cloud của hãng ở MVP (phụ thuộc tài khoản của chủ quán, dữ liệu đi ra ngoài).

## 2.6 Độ tin cậy kết nối

| Tình huống | Xử lý |
|---|---|
| Luồng sự kiện im lặng | Watchdog: Dahua không có heartbeat 15 s, Hikvision không có dữ liệu 30 s, ONVIF `PullMessages` lỗi 2 lần liên tiếp thì đóng và kết nối lại |
| Kết nối lại | Backoff 1, 2, 4, 8, 16, 30 s, giữ ở 30 s. Sau 60 s chưa lên thì phát `nvr_events_down` |
| Sai mật khẩu (401 liên tục) | Dừng thử sau 3 lần để tránh khóa tài khoản trên đầu ghi, phát `device_auth_failed` |
| Lệch giờ | So `ts_device` với `ts_received`, phát `clock_skew` khi lệch > 60 s. Logic chỉ dùng `ts_received` |
| Đầu ghi giới hạn số phiên | Một connector giữ **một** luồng sự kiện cho cả đầu ghi, không mở theo từng kênh |

**Tài khoản:** hướng dẫn người cài tạo tài khoản riêng `apg` trên đầu ghi, quyền xem trực tiếp và nhận sự kiện, không có quyền cấu hình. Mật khẩu lưu bằng Windows DPAPI (phạm vi máy), không bao giờ trả về qua API.

## 2.7 Nhập luồng RTSP (MVP-1)

| Hạng mục | Lựa chọn |
|---|---|
| Thư viện | **FFmpeg 7 bản LGPL** (liên kết động, không bật `--enable-gpl`) qua binding .NET (`Sdcb.FFmpeg` hoặc `FFmpeg.AutoGen`), `rtsp_transport=tcp`, timeout socket 5 s |
| Giải mã | Phần cứng qua **D3D11VA** (Intel Quick Sync, cả H.264 và H.265 từ Intel đời 6), tự rơi về CPU nếu lỗi. Thu nhỏ khung bằng `sws_scale` về kích thước ROI trước khi chép sang bộ nhớ của mô hình, để không chép khung 640×360 đầy đủ nhiều lần |
| Luồng | **Chỉ sub stream** (640×360 hoặc D1). Main stream chỉ lấy 1 ảnh chụp qua API đầu ghi khi cần ảnh sắc nét |
| Chế độ nhàn | `skip_frame = NONKEY`: chỉ giải mã khung I. Với GOP 2 s là khoảng 0,5 fps gần như không tốn CPU |
| Chế độ hoạt động | Giải mã mọi khung, lấy mẫu 5–8 fps cho suy luận. Bật khi có chuyển động trong ROI hoặc sự kiện đầu ghi; giữ 45 s, gia hạn khi còn chuyển động |
| Phát hiện chuyển động rẻ | Ảnh xám 160×90 trong ROI bãi xe, trừ nền trung bình trượt, ngưỡng theo diện tích. Chạy trên khung I ở chế độ nhàn |
| Bộ đệm trước sự kiện | Vòng 15 s **gói tin đã mã hóa** (không giải mã), để cắt clip bằng remux sang MP4 mà không mã hóa lại |
| Clip | 10 s trước + 10 s sau lượt rời hoặc sự kiện. Lưu ở `media/clips/`, mã hóa AES-GCM (xem [07](07-van-hanh.md)). Camera có vùng `privacy_mask`: giải mã, tô đen và mã hóa lại bằng bộ mã hóa phần cứng `h264_mf`/`h264_qsv` (có trong bản LGPL, không cần x264 GPL) thay vì remux |
| Lấy mẫu định kỳ | Dù không có chuyển động, chạy detector 1 lần mỗi 60 s để làm mới trạng thái ô (Codex review mục 5.3) |

```mermaid
stateDiagram-v2
  [*] --> Connecting
  Connecting --> Idle: nhận khung đầu tiên
  Connecting --> Backoff: lỗi
  Backoff --> Connecting: hết thời gian chờ
  Idle --> Active: chuyển động ROI / sự kiện đầu ghi / lấy mẫu định kỳ
  Active --> Idle: 45 s không chuyển động
  Idle --> Backoff: 15 s không có khung (camera_offline)
  Active --> Backoff: 15 s không có khung (camera_offline)
```

## 2.8 Thứ tự ưu tiên lấy luồng

1. RTSP **qua đầu ghi** (một mật khẩu, một địa chỉ, đầu ghi đã lo kết nối lại camera).
2. RTSP trực tiếp từ camera nếu đầu ghi giới hạn số luồng xem từ xa.
3. Kiểm tra lúc cài: mở sub stream của camera mục tiêu, đo fps thực, độ phân giải, codec (H.264 hay H.265), rồi chạy đo tải thực tế (TUY-117) với chuyển động liên tục và phần mềm bán hàng đang chạy.
