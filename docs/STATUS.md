# Trạng thái chi tiết các thành phần

> Chuyển từ README cũ. Xem [README](../README.md) để bắt đầu.

## Trạng thái (21/11/2026)

MVP-0 scaffold (TUY-106) và phần đầu của nhận sự kiện đầu ghi (TUY-107/108):

| Phần | Trạng thái |
|---|---|
| `src/Apg.Core/Events` | `NvrEvent` chuẩn hóa, `EventStateCoalescer` (gộp active lặp lại thành Start/Stop sau 3 s) |
| `src/Apg.Connectors/Multipart` | Parser multipart dài hạn trên `PipeReader`, có và không có `Content-Length` |
| `src/Apg.Connectors/Hikvision` | Parser `EventNotificationAlert` XML và JSON → `NvrEvent`, chặn DTD/XXE |
| `src/Apg.Connectors/Dahua` | Parser `Code=...;action=...;index=...;data={...}` → `NvrEvent` |
| `src/Apg.Connectors/Streaming` | `NvrEventSubscription`: một luồng cho cả đầu ghi, Digest auth, watchdog (Dahua 15 s, Hikvision 30 s), backoff 1→30 s, `EventsDown` sau 60 s, dừng sau 3 lần 401 |
| `src/Apg.Connectors/Onvif`, `Discovery` | SOAP ONVIF tối giản (WS-UsernameToken, GetDeviceInformation/Profiles/StreamUri/SnapshotUri), sự kiện PullPoint cho camera hãng khác (TUY-109, vendor `onvif`), WS-Discovery |
| `src/Apg.Core/Schedule` | Lịch tuần (qua đêm, ngày đóng cửa, giờ riêng), `Armed.IsArmed/NextChange` với quán vắng, tạm dừng, `armed_policy` |
| `src/Apg.Core/Rules` | R0: chống dội 20 s, motion thô ≥ 2 lần/10 s, high/medium, tự đóng 2 phút, ảnh lúc nhận và +2 s; cầu sang cảnh báo |
| `src/Apg.Core/Alerts` | Alert manager: gộp theo nguồn, chỉ nâng mức, chuông 1 lần/10 s, nhắc 30 s, unacknowledged 2 phút, shadow |
| Vùng/vạch, dò thiết bị | `GET/PUT /cameras/{id}/zones` (kiểm đa giác đơn, vạch có hướng, ô chồng ≤ 20%), `POST/GET /discovery/scans` (WS-Discovery + quét cổng 80/554/8000/37777 trên dải /24) |
| Lắp đặt | `POST /devices/{id}/event-test` (nghe thử, kết luận smart/motion thô), `POST /cameras/{id}/zones/sync-nvr` (đọc vùng/vạch Hikvision) |
| Hợp đồng, CI | `contracts/openapi.json` sinh bằng `dotnet run --project src/Apg.Edge -- export-openapi`; `.github/workflows/ci.yml`: build/test Linux + Windows, kiểm openapi.json khớp code, kiểm giấy phép NuGet, build/test web khi có `web/` |
| `tools/Capture` | `apg-capture discover/probe/watch/record` để khảo sát thiết bị thật, xem [hướng dẫn thử Ezviz](docs/huong-dan-thu-ezviz.md) |
| `src/Apg.Edge` | Dịch vụ cổng 8640: SQLite (migration 0001 theo 06), `GuardEngine` (đầu ghi → R0 → alert manager, quét 1 s), `DeviceSupervisor`, ảnh chụp mã hóa AES-GCM + URL ký 15 phút, REST + WebSocket MVP-0 theo 06 mục 6.5–6.6, Idempotency-Key, phục vụ `wwwroot` (web/dist) |
| `tools/FakeNvr` | Phát lại fixture qua `/ISAPI/Event/notification/alertStream` và `/cgi-bin/eventManager.cgi` |
| Nghiệm thu, nhật ký | `/commissioning/runs` (LD-08 bản MVP-0: lượt lối ra, rút dây, đề xuất xếp loại), `/audit-log`, `/data/erase`; web mục "Nghiệm thu" và "Dữ liệu và quyền riêng tư" |
| `src/Apg.Tray` | Ứng dụng khay WinForms: chuông quầy (âm WAV tự sinh), toast, "Đang kiểm tra", báo động khi mất dịch vụ 10 s; logic ở `Apg.Core/Client` có test |
| Bộ cài | `packaging/windows/Product.wxs` (WiX v5: dịch vụ apg-edge tự khởi động lại, tray tự chạy, mở cổng 8640 mạng Private), `build.ps1`, `.github/workflows/release.yml` (MSI chưa ký số) |
| `src/Apg.Vision` (MVP-1) | `apg-vision`: nguồn file/RTSP qua FFmpeg → YOLOX/OSNet bằng API C OpenVINO → ByteTrack → homography → ô/vé/lượt rời → cảnh báo; khớp tham chiếu research; xuất track thật cho tools/Replay. Xem [README](src/Apg.Vision/README.md) |
| Shadow mode (TUY-126) | Lấy mẫu lượt rời mỗi ngày (100% có báo, 10% silent có trọng số, vé lost, giờ dàn dựng), `/review/queue` gán nhãn, `/metrics/shadow` chỉ số theo quán và day/ir kèm cổng đạt/không đạt (`Apg.Core/Shadow`) |
| apg-vision dưới apg-edge (TUY-115) | `VisionSupervisor` chạy `apg-vision serve` cho mỗi camera bãi xe bật AI (`stream_url`, đã hiệu chỉnh), JSON qua stdin/stdout; apg-edge lưu vé/lượt rời, cảnh báo shadow, gửi trạng thái giám sát và lần ra cửa từ đầu ghi. Xem [README](src/Apg.Vision/README.md) |
| Chưa làm | Ký số Authenticode (cần chứng chỉ), timeline, sync-nvr cho Dahua, cảnh báo lệch giờ, ring buffer/cắt clip và giải mã phần cứng cho apg-vision, đóng gói apg-vision vào MSI |

Fixture trong `tests/fixtures/` hiện **chỉ là dữ liệu tự dựng** (`synthetic-*`), phải thay bằng bản ghi thật ở TUY-100.

`Apg.Tray` build được trên Linux (EnableWindowsTargeting) nhưng chỉ chạy trên Windows.

